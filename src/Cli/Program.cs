using System.Globalization;
using System.Text.Json.Nodes;
using PoE2PriceTool;
using PoE2PriceTool.Pricing;
using PoE2PriceTool.Stash;

// The command line: the same engine as the window, for checking each part without it.
//   header                 the header's prices from GGG's Currency Exchange history
//   tabs [account]         read and price your public tabs (account from settings.json if not given)
//   bases                  price every base in crafting-bases.json
//   stats <words>          trade site stat texts holding the words (for writing the JSON files)
//   classes                the trade site's item categories
//   sample <category> [n]  price n live rare listings of a category (e.g. accessory.ring) with notable-affixes.json
//   livetest [searchId]    one live search connection with a made-up session (no sign-in needed): what the site answers, and the app's status lines
//   monitor <search id or link> [minutes] [runs]   the price monitor: the search run `runs` times (2), `minutes` apart (30; 0.5 allowed), each run
//                          compared with the one before (with the last recorded run first, if any) and written to its data file in data/monitor
//   tiers-check [--fix]    the learned tier table (data/tiers.json) against RePoE's one-line ladders; --fix takes out only the entries that disagree,
//                          after copying the file to data/tiers.before-fix.<time>.json; refused while the window app is open
//   guard                  the request guard's state
//   pob-import <file | link> [--code <out>] [--all]   a Path of Building build read as the Skill tree page's importer reads it: counts per tree, skill set and
//                          item set. A link is one request to its site; a file none
//   parse-check [file]     every copied item in data/checks.jsonl (or the file given) read by the copy parser, with the price check's full item display
//                          fields per item; starts no engine and makes no request
//   game-mods [class] [--rebuild] [--game <dir>]   the modifier groups read from the game's own files (GameFiles): with no class, every class's group
//                          counts; with a class ("Ring" or "Rings"), its groups, families, lines and tiers; --rebuild ignores data/cache/game-mods.json.
//                          Starts no engine and makes no request (the game's files read-only, RePoE's and the trade site's cached files from the data folder)
//                          --pretend-changed Mods,Essences: those tables treated as no longer fitting the schema (GAME TABLE CHANGED's check; not cached)
//   game-data [--game <dir>] [--accept] [--check]   the Compendium's data sets rebuilt from the game's own files into data/game (modifiers, bases,
//                          uniques, skills, areas, manifest) and the manifest's counts and check lines printed - the release-day run; --accept writes a
//                          set even when GAME DATA SHRANK; --check builds in memory and writes nothing. First asks RePoE's base_items and mods
//                          files and the trade site's stats and items lists again (one request each, 30 s each at most; offline each keeps its
//                          cached copy and says so; the trade site's lists are not asked while the window app runs - it refreshes them itself); ends
//                          with the learned check line (its marks written). --check and --start-check ask no site
//   game-data rolls <mod id>... | attributes | favourites [--star <base>] [--unstar <base>] | unique-base <name>...   the checks of the data the
//                          Compendium and the crafting page read (GameDataChecks): where a modifier rolls, the armour bases' attributes against their
//                          tags, the favourites and the base lists' order, a unique's base from the trade site's cached item list. No game, no request
//   pob2-uniques [--local] [name ...]   Path of Building 2's unique files as the uniques build reads them: where, how many, the named uniques' parsed
//                          lines; --local reads the Path of Building 2 on this PC (read only). No request
//   game-data weights <mod id> | game-data poe2db-crawl [--all] [--cap n] | game-data poe2db-compare [--all]   poe2db.tw (Poe2DbCommand): a tier's
//                          weights per class page; the polite crawler (pages over 7 days old, or --all, 3 s apart, then the weights built); the
//                          launch-day compare of poe2db's saved pages against data/game
//   game-data skill <name> [--levels 1,20]   a gem of data/game/skills.json: kind, uncut gem, gem cutting groups, weapon types, sources and its
//                          tooltip lines at those levels (1 and its last when not given); reads the file only
//   game-table <Table> [filter] [--max n] | game-table --file <game path> <out file>   one of the game's tables row by row as the schema reads
//                          it (filter: a regex or "#12-20"), or a game file copied out as text; read-only, no request
//   learned [--check]      data/learned-from-copies.json listed (what copies taught the app), then the learned check line; --check also shows what
//                          the game's files, RePoE and the trade site's lists (as the data folder holds them) now have, without writing anything. No request
//   campaign-log <file> [--follow [seconds]] | campaign-log --where   campaign mode's game log reader: the file read start to end (each change of
//                          zone or level, then the final state); --follow then runs the live reader on it; --where prints only the game log's path
//   tree-log-points <log> [--append <more>] [--expect p,w]   the Skill tree's count of quest Passive / Weapon Set Passive Skill Points for the
//                          character of the last level-up line (Core GameLogPoints); --append checks the update on a temp copy; never the name
//   craft-odds [file] [--makers]   the odds and costs of every outcome in a crafting-bases.json (CraftOddsCommand), as the Crafting bases page shows
//                          them; --makers lists what could make each line; no trade request
//   bone-odds-check        round 116: the bones' pick of three and the weights shown (BoneOddsCheck), on made-up numbers; no file, no request
//   uniques-check          Headhunter and Mageblood in the title bar (TrackedUniquesCheck): their searches, saved hours, change and pace; no trade request
//   flat-count-check       round 132: the "any one flat damage" pseudo line (FlatCountCheck) - its count group with min 1, one filter per element at the
//                          tier's lowest roll, the "and" group unchanged, none when unticked - on made-up gloves, a ring and a sword; no trade request
//   well-check [picture.png | picture.gray width height]  round 133: the Well of Souls' options matched to their tiers (WellOfSoulsCheck); with a
//                          picture, only its matched option lines are printed; no trade request
//   chaos-roll-check      round 136: the chaos roller (Core ChaosRoll, ChaosRollCheck) - its judging of made-up rings copied with Ctrl+Alt+C (life T2
//                          wanted: T3 no, T2 and T1 yes; any one / all of two) and its loop on a made-up game (the hit, "did not change", the limit,
//                          the stack, his stop); no mouse, no key, no clipboard, no trade request
//   timeless-check        round 137: a timeless jewel searched by its seed, any conqueror (TimelessCheck) - made-up Heroic Tragedy (advanced and
//                          plain copy) and Undying Hate: the line read as one stat, the count group of every conqueror at the seed, none when unticked; no trade request
//   catalyse-check        round 138: the Omen of Catalysing Exaltation (CatalyseCheck) - its table, the catalysts for a line, and the odds on made-up
//                          rings: the line's weight 5x at 20% quality (7.5x on a Breach Ring), lower with another type's catalyst; no trade request
//   chaos-swap-check      round 146: a Chaos Orb's draw leaves out the modifier it took off (ChaosSwapCheck) - made-up Massive Mitts; no request
//   filter-check <filter> [out.filter]   the loot filter engine on a copy of a filter (FilterCheckCommand)
//   filter-every <filter> ...            every item on every shelf and every base from every tier, on each filter (FilterEveryCommand)
//   filter-shown <filter> [kind] [area] [ilvl]  every base of a kind, magic and rare, tiers 1 to 5 in maps through a filter: where it shows (FilterShownCommand)
//   waystones-check [picture.gray w h gameHeight]   the Waystone pricer (WaystoneCheck): groups, searches, the page's grid on a picture, the read of a page
//                          with a made-up mouse and game; no trade request, nothing moved
//   waystones-price <page.json>   a page of copied Waystones priced with real trade searches
//   pages-check [waystones.gray w h tablets.gray w h shop.gray w h]   the Tablets page and his shop (PagesCheck): told apart on his pictures, read, priced from
//                          searches at hand, the asking prices; no trade request
//   tablets-price <page.json>   copied tablets priced with real trade searches
//   tier-check <file>      the in-game overlay's tier check on an item copied in the game (Overlay/TierCheck): per modifier its tier and range, the best
//                          tier at the item's level, how far below it is, low / mid / high roll, the item level its tier needs; no trade search
//   query <file> [box=n]   the trade query the price check page would send first for an item copied in the game, its "At least" boxes given as the
//                          site's filter names (dps, pdps, edps, ar, ev, es); built and printed, never sent
//   guard-overlap-check   the request guard against a made-up slow site in memory: his request sent while a background one waits for its answer,
//                          requests overlapping, the limit kept, the background share kept (round 115; set POE2PT_DATA to a scratch folder)
//   iron-sockets-check   the sockets the Greater Iron Rune price fills on made-up items (with none of its own: as many as Artificer's Orbs give its
//                          class), and the page's socket limit (round 115); no engine, no request
//   made-weapon-check    a made weapon's damage per second, physical and elemental, on made-up bases (round 115b, Path of Building's way)
//   new-item-check [--no-price]   the price check's New item list (NewItemChoice): the round 13 search beside today's, each kind and quick pick,
//                          Lifesprig found and its "same unique" query (built, never sent; --no-price starts no engine) - src/Cli/NewItemCheck.cs

var cmd = args.Length > 0 ? args[0] : "help";
if (cmd is "help" or "-h" or "--help")
{
    Console.WriteLine("commands: header | tabs [account] | bases | stats <words> | classes | sample <category> [n] | copy <file> | roundtrip <category> [n] | tiercheck <category> [n] | livetest [searchId] | monitor <search id or link> [minutes] [runs] | modifiers [file] | tiers-check [--fix] | guard | parse-check [file] | game-mods [class] [--rebuild] | game-data [--accept] [--check] | game-data skill <name> [--levels 1,20] | game-table <Table> [filter] | pob2-uniques [--local] [name ...] | game-data rolls <mod id>... | game-data attributes | game-data favourites [--star <base>] [--unstar <base>] | game-data unique-base <name>... | learned [--check] | campaign-log <file> [--follow [seconds]] | campaign-log --where | travel-check | kept-check | buy-fetch-check | tier-check <file> | craft-odds [file] [--makers] | bone-odds-check | query <file> [ev=500 ...]");
    return 0;
}
// Before the engine: it reads only the file and RePoE's cached base list (Dillon 12-06 06:52: "I'd rather just have the full item display").
if (cmd == "parse-check") return ParseCheck.Run(args.Length > 1 ? args[1] : Paths.Data("checks.jsonl"));
if (cmd == "game-mods") return await GameModsCommand.Run(args.Skip(1).ToArray());
// The uniques' source forced for a check (POE2PT_POB2_SOURCE=download | install): the command line's only - the window app never reads the variable.
PoE2PriceTool.GameFiles.Pob2Uniques.SourceOverride = Environment.GetEnvironmentVariable("POE2PT_POB2_SOURCE") ?? "";
if (cmd == "game-data") return await GameDataCommand.Run(args.Skip(1).ToArray());
if (cmd == "pob2-uniques") return Pob2UniquesCommand.Run(args.Skip(1).ToArray());
if (cmd == "game-table") return GameTableCommand.Run(args.Skip(1).ToArray());
if (cmd == "learned") return await LearnedCommand.Run(args.Skip(1).ToArray());
if (cmd == "game-art") return await GameArtCommand.Run(args.Skip(1).ToArray());
if (cmd == "campaign-log") return CampaignLogCommand.Run(args.Skip(1).ToArray());
if (cmd == "tree-log-points") return TreeLogPointsCommand.Run(args.Skip(1).ToArray()); // T109: the Skill tree's quest points from a log (src/Cli/TreeLogPointsCommand.cs)
if (cmd == "new-item-check") return await NewItemCheck.Run(args.Skip(1).ToArray());
// Travel to Hideout's answers read as the live search reads them (no request is sent): the whisper endpoint's answers the 12-06 research found; then
// Direct Whisper's (12-07): its answers, a listing's whisper token, the button it gets, Copy whisper's text not priced, the raw dump without the token.
if (cmd == "travel-check")
{
    var cases = new (int Status, string Body, string Expect)[]
    {
        (200, "{\"success\":true}", "Travelling"),
        (200, "{\"success\": false}", "InDemand"),
        (200, "{\"success\":false,\"continue\":\"made.up.continue\"}", "InDemand"),
        (404, "{\"error\":{\"code\":1,\"message\":\"Item no longer available\"}}", "Refused"),
        (400, "{\"error\":{\"code\":2,\"message\":\"Your account must be in-game\"}}", "Refused"),
        (200, "{\"error\":{\"code\":3,\"message\":\"Rate limit exceeded\"}}", "Refused"),
        (403, "{\"error\":{\"code\":6,\"message\":\"Forbidden\"}}", "Refused"),
        (200, "{\"error\":{\"code\":7,\"message\":\"Temporarily Unavailable\"}}", "Refused"),
        (401, "{\"error\":{\"code\":8,\"message\":\"Unauthorized\"}}", "Refused"),
        (200, "{\"success\": true, \"error\": null}", "Travelling"),
        (200, "{\"error\": \"Item no longer available\"}", "Refused"),
        (200, "{\"success\": null}", "Refused"),
        (200, "{\"success\": \"true\"}", "Refused"),
        (200, "{}", "Travelling"),
        (200, "", "Refused"),
        (200, "<html>sign in</html>", "Refused"),
        (500, "<html>oops</html>", "Refused"),
    };
    var wrong = 0;
    foreach (var (status, body, expect) in cases)
    {
        var (answer, why) = PoE2PriceTool.Live.LiveSearchService.ReadTravel(status, body);
        var right = answer.ToString() == expect;
        if (!right) wrong++;
        Console.WriteLine($"{(right ? "OK   " : "WRONG")} HTTP {status} {body,-66} -> {answer}{(why.Length > 0 ? " - " + why : "")}");
    }
    // Direct Whisper (Dillon 12-07 01:37 UTC: "it should support direct whispers"): the same endpoint's answers read for a whisper (ReadWhisper) - the
    // research's answers (poe2-oracle's whisper.rs tests: sent, a 2xx not done, signed out, forbidden, not found, rate limit) and Travel's samples.
    var whisperCases = new (int Status, string Body, string Expect)[]
    {
        (200, "{\"success\":true}", "Whispered"),
        (200, "{\"success\": false}", "NotSent"),
        (400, "{\"error\":{\"code\":2,\"message\":\"Your account must be in-game\"}}", "Refused"),
        (404, "{\"error\":{\"code\":1,\"message\":\"Resource not found\"}}", "Refused"),
        (429, "{\"error\":{\"code\":3,\"message\":\"Rate limit exceeded\"}}", "Refused"),
        (401, "{\"error\":{\"code\":8,\"message\":\"Unauthorized\"}}", "SignedOut"),
        (403, "{\"error\":{\"code\":6,\"message\":\"Forbidden\"}}", "SignedOut"),
        (401, "<html>sign in</html>", "SignedOut"),
        (403, "<html>a browser check page</html>", "Refused"),
        (200, "{\"error\":{\"code\":7,\"message\":\"Temporarily Unavailable\"}}", "Refused"),
        (200, "{}", "NotSent"),
        (200, "{\"success\": null}", "NotSent"),
        (200, "", "NotSent"),
        (200, "<html>sign in</html>", "NotSent"),
        (500, "<html>oops</html>", "Refused"),
    };
    foreach (var (status, body, expect) in whisperCases)
    {
        var (answer, why) = PoE2PriceTool.Live.LiveSearchService.ReadWhisper(status, body);
        var right = answer.ToString() == expect;
        if (!right) wrong++;
        Console.WriteLine($"{(right ? "OK   " : "WRONG")} whisper HTTP {status} {body,-58} -> {answer}{(why.Length > 0 ? " - " + why : "")}");
    }
    // A fetched in person listing (made-up seller and tokens): its whisper token read beside the hideout token, the button it gets, the line it starts
    // with; its whisper text is not taken for a copied item (Copy whisper's text is never priced); the raw dump drops the whisper token.
    const string listingJson = """
        {"id":"check1","item":{"name":"","typeLine":"Divine Orb","frameType":5},
         "listing":{"indexed":"2026-12-07T01:00:00Z","account":{"name":"MadeUpSeller#0001","online":{"league":"Standard"}},
                    "price":{"type":"~price","amount":1,"currency":"exalted"},
                    "whisper":"@MadeUpChar Hi, I would like to buy your Divine Orb listed for 1 exalted in Standard (stash tab \"~price\"; position: left 1, top 1)",
                    "whisper_token":"made.up.whispertoken"}}
        """;
    using (var doc = System.Text.Json.JsonDocument.Parse(listingJson))
    {
        var l = PoE2PriceTool.Net.Listing.Parse(doc.RootElement)!;
        var noToken = new PoE2PriceTool.Net.Listing { Item = l.Item, Whisper = l.Whisper };
        var run = new PoE2PriceTool.Live.LiveRun { Spec = new PoE2PriceTool.Live.LiveSearchSpec { Name = "check" } };
        var hit = new PoE2PriceTool.Live.LiveHit(run, l, DateTime.Now, PoE2PriceTool.Live.LiveSearchService.InPersonText(l));
        var copyHit = new PoE2PriceTool.Live.LiveHit(run, noToken, DateTime.Now, PoE2PriceTool.Live.LiveSearchService.InPersonText(noToken));
        void Check(string what, bool ok)
        {
            if (!ok) wrong++;
            Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}");
        }
        Check($"listing read: whisper token \"{l.WhisperToken}\", hideout token \"{l.HideoutToken}\"", l.WhisperToken == "made.up.whispertoken" && l.HideoutToken == "");
        Check($"with the token: Whisper (CanWhisper {hit.CanWhisper}, CanCopyWhisper {hit.CanCopyWhisper}) - \"{hit.Travel}\"", hit.CanWhisper && !hit.CanCopyWhisper && !hit.CanTravel);
        Check($"without it: Copy whisper (CanWhisper {copyHit.CanWhisper}, CanCopyWhisper {copyHit.CanCopyWhisper}) - \"{copyHit.Travel}\"", !copyHit.CanWhisper && copyHit.CanCopyWhisper);
        Check("the whisper text is not taken for a copied item (the price check drops it, no search)", !PoE2PriceTool.Clipboard.CopiedItemParser.LooksLikeItem(l.Whisper));
        var dumpDir = Path.Combine(Path.GetTempPath(), "poe2pt-rawdump-check-" + Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("POE2PT_RAW_DUMP", dumpDir);
        try
        {
            PoE2PriceTool.Net.RawDump.Save("whisper-check", "{\"result\":[" + listingJson + "]}");
            var saved = Directory.Exists(dumpDir) ? Directory.GetFiles(dumpDir).Select(p => File.ReadAllText(p)).ToList() : new List<string>();
            Check($"raw dump: {saved.Count} file, no whisper token in it, the whisper text kept",
                saved.Count == 1 && !saved[0].Contains("whisper_token") && !saved[0].Contains("made.up.whispertoken") && saved[0].Contains("\"whisper\""));
        }
        finally
        {
            Environment.SetEnvironmentVariable("POE2PT_RAW_DUMP", null);
            if (Directory.Exists(dumpDir)) Directory.Delete(dumpDir, recursive: true);
        }
    }
    var total = cases.Length + whisperCases.Length + 5 + await WhisperAndOfferChecks();
    Console.WriteLine(wrong == 0 ? $"ALL {total} OK" : $"{wrong} WRONG");

    // D-93 (the automatic whisper, Settings' "Auto travel also whispers"), the fresh check's F1-F6, D-94 (Whisper only on in person finds), D-95 / D-96
    // (Make offer and its currencies): made-up listings, a stand-in for the whisper endpoint (no request is sent), the settings read as an old file has
    // them. Returns how many lines it checked.
    async Task<int> WhisperAndOfferChecks()
    {
        var n = 0;
        void Check(string what, bool ok)
        {
            n++;
            if (!ok) wrong++;
            Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}");
        }
        static PoE2PriceTool.Net.Listing Parse(string json)
        {
            using var d = System.Text.Json.JsonDocument.Parse(json);
            return PoE2PriceTool.Net.Listing.Parse(d.RootElement)!;
        }
        static string InPerson(string id, string online, string token) =>
            "{\"id\":\"" + id + "\",\"item\":{\"name\":\"Dusk Coil\",\"typeLine\":\"Ruby Ring\",\"frameType\":2},\"listing\":{\"account\":{\"name\":\"MadeUpTrader#2222\",\"online\":" + online +
            "},\"stash\":{\"name\":\"sale\",\"x\":2,\"y\":1},\"price\":{\"type\":\"~price\",\"amount\":40,\"currency\":\"exalted\"},\"whisper\":\"@MadeUpTraderChar Hi, I would like to buy your Dusk Coil Ruby Ring\",\"whisper_token\":\"" + token + "\"}}";
        static string Buyout(string id, string currency, string extra) =>
            "{\"id\":\"" + id + "\",\"item\":{\"name\":\"Storm Loop\",\"typeLine\":\"Sapphire Ring\",\"frameType\":2},\"listing\":{\"fee\":12,\"account\":{\"name\":\"MadeUpMerchant#4444\",\"lastCharacterName\":\"MadeUpMerchantChar\",\"online\":null}," +
            "\"stash\":{\"name\":\"shop\",\"x\":2,\"y\":8},\"price\":{\"type\":\"~b/o\",\"amount\":15,\"currency\":\"" + currency + "\"},\"hideout_token\":\"made.up.hideouttoken\"" + extra + "}}";
        var online = Parse(InPerson("p1", "{\"league\":\"Standard\"}", "made.up.whisper.one"));
        var online2 = Parse(InPerson("p2", "{\"league\":\"Standard\",\"status\":\"afk\"}", "made.up.whisper.two"));
        var offline = Parse(InPerson("p3", "null", "made.up.whisper.three"));
        var buyout = Parse(Buyout("b1", "exalted", ",\"whisper_token\":\"made.up.whisper.buyout\",\"whisper\":\"@X Hi\""));
        var run = new PoE2PriceTool.Live.LiveRun { Spec = new PoE2PriceTool.Live.LiveSearchSpec { Name = "check", AutoTravel = true } };
        PoE2PriceTool.Live.LiveHit Hit(PoE2PriceTool.Net.Listing l, string travel) => new(run, l, DateTime.Now, travel);

        // F2: an offline seller gets Copy whisper; an away one Whisper.
        Check($"F2 offline seller: Copy whisper, not Whisper - \"{PoE2PriceTool.Live.LiveSearchService.InPersonText(offline)}\"",
            !offline.SellerOnline && !Hit(offline, "").CanWhisper && Hit(offline, "").CanCopyWhisper);
        Check("F2 an away seller (online with status afk): Whisper", online2.SellerOnline && Hit(online2, "").CanWhisper);
        // D-94: "There should only be a whisper button if it's a in-person trade."
        var buyHit = Hit(buyout, "travel refused: HTTP 404: Item no longer available (code 1)");
        Check("D-94 a buyout find with a whisper token in its data: Travel only (no Whisper, no Copy whisper, none after a refused Travel)",
            buyHit.CanTravel && !buyHit.CanWhisper && !buyHit.CanCopyWhisper && !buyHit.WhisperTrouble);
        // F4: a Whisper that did not go also offers Copy whisper.
        Check("F4 a refused Whisper also offers Copy whisper", Hit(online, "whisper refused: HTTP 400: Your account must be in-game (code 2)").WhisperTrouble
            && Hit(online, "whisper: no answer in 30 s - look in the game's chat before pressing again").WhisperTrouble && !Hit(online, "whispered: the site sent your whisper to the seller").WhisperTrouble);
        Check("F1 a 2xx that is not \"success\": true reads not understood, never sent: " + PoE2PriceTool.Live.LiveSearchService.ReadWhisper(200, "{}").Why,
            PoE2PriceTool.Live.LiveSearchService.ReadWhisper(200, "{}").Why.StartsWith("the site's answer was not understood (HTTP 200 {}", StringComparison.Ordinal));

        // Settings as an old settings.json has them (no autoWhisper, no alchemyInOffers).
        var old = System.Text.Json.JsonSerializer.Deserialize<PoE2PriceTool.Config.Settings>("{\"league\":\"Standard\",\"performanceMode\":true}", PoE2PriceTool.Config.ConfigStore.Options)!;
        Check($"an old settings.json: Auto travel also whispers {old.AutoWhisper} (off), Alchemy in offers {old.AlchemyInOffers} (on)", !old.AutoWhisper && old.AlchemyInOffers);

        // The automatic whisper (D-93), with a stand-in for the endpoint; each service gets a tab of its own (the pause and the listings acted on are
        // the tab's).
        var eng = new Engine();
        var sent = new List<string>();
        var answer = "{\"success\":true}";
        PoE2PriceTool.Live.LiveRun NewRun(bool auto = true) => new() { Spec = new PoE2PriceTool.Live.LiveSearchSpec { Name = "check", AutoTravel = auto } };
        var hits = new List<PoE2PriceTool.Live.LiveHit>();
        PoE2PriceTool.Live.LiveSearchService Service()
        {
            var created = new PoE2PriceTool.Live.LiveSearchService(eng)
            {
                SaveChanges = false, Session = () => Task.FromResult<string?>("POESESSID=stand-in-session"),
                WhisperEndpointStandIn = body => { sent.Add(body); return Task.FromResult((200, answer)); },
            };
            created.Found += h => hits.Add(h);
            return created;
        }
        PoE2PriceTool.Net.Listing InPersonFind(string id) => Parse(InPerson(id, "{\"league\":\"Standard\"}", "made.up.whisper." + id));
        var svc = Service();
        var tab = NewRun();
        eng.Settings.AutoWhisper = false;
        await svc.CheckFindsAsync(tab, [online]);
        Check($"D-93 setting off, Auto travel on: an in person find is not whispered (requests {sent.Count}) - \"{hits[^1].Travel}\"", sent.Count == 0 && hits[^1].Travel.StartsWith("in person", StringComparison.Ordinal));
        eng.Settings.AutoWhisper = true;
        await svc.CheckFindsAsync(tab, [InPersonFind("a1"), online2]);
        Check($"D-93 setting on: the first new in person find is whispered once (requests {sent.Count}) - \"{hits[^2].Travel}\"",
            sent.Count == 1 && sent[0].Contains("made.up.whisper.a1") && hits[^2].Travel.StartsWith("whispered", StringComparison.Ordinal));
        Check($"D-93 the frame's second find is not, drawn as a note (no Copy whisper) - \"{hits[^1].Travel}\"",
            hits[^1].Travel.StartsWith("not whispered by itself: an automatic whisper went out", StringComparison.Ordinal) && !hits[^1].WhisperTrouble);
        await svc.CheckFindsAsync(tab, [InPersonFind("a2")]);
        Check($"D-93 a second within 15 s waits (requests {sent.Count}) - \"{hits[^1].Travel}\"", sent.Count == 1 && hits[^1].Travel.Contains("(one automatic action every 15 s)"));
        await svc.CheckFindsAsync(tab, [buyout]);
        Check($"M4 a buyout within 15 s of an automatic whisper says so (requests {sent.Count}) - \"{hits[^1].Travel}\"",
            sent.Count == 1 && hits[^1].Travel.StartsWith("not travelled: an automatic whisper went out", StringComparison.Ordinal));
        await Service().CheckFindsAsync(NewRun(auto: false), [InPersonFind("a3")]);
        Check($"D-93 a tab with Auto travel off is not whispered by itself (requests {sent.Count})", sent.Count == 1 && hits[^1].Travel.StartsWith("in person", StringComparison.Ordinal));
        sent.Clear();
        await Service().CheckFindsAsync(NewRun(), [buyout, InPersonFind("a4")]);
        Check($"D-93 setting on: a buyout find still travels first (requests {sent.Count}, {(sent.Count > 0 ? sent[0] : "")}) - \"{hits[^2].Travel}\" / \"{hits[^1].Travel}\"",
            sent.Count == 1 && sent[0].Contains("made.up.hideouttoken") && hits[^2].Travel.StartsWith("travelling", StringComparison.Ordinal)
            && hits[^1].Travel.StartsWith("not whispered by itself: a travel went out", StringComparison.Ordinal));

        // An ordinary refusal: written on the card, sent once, the gap given back, no pause; the same listing again never by itself (M2).
        sent.Clear();
        answer = "{\"error\":{\"code\":1,\"message\":\"Item no longer available\"}}";
        var svc3 = Service();
        var tab3 = NewRun();
        var b1 = InPersonFind("b1");
        await svc3.CheckFindsAsync(tab3, [offline, b1]);
        Check($"D-93 an offline seller is skipped; a refused automatic whisper is written on the card, sent once, no pause - \"{hits[^1].Travel}\"",
            sent.Count == 1 && hits[^2].Travel.StartsWith("in person - the seller is offline", StringComparison.Ordinal) && hits[^1].Travel.StartsWith("whisper refused", StringComparison.Ordinal)
            && hits[^1].WhisperTrouble && tab3.AutoPaused is null);
        await svc3.CheckFindsAsync(tab3, [b1]);
        Check($"M2 the same listing sent again in a later frame is not whispered by itself again (requests {sent.Count}) - \"{hits[^1].Travel}\"",
            sent.Count == 1 && hits[^1].Travel.StartsWith("not whispered by itself: the tool already whispered this listing once", StringComparison.Ordinal) && !hits[^1].WhisperTrouble);
        // M1: signed out pauses the tab; nothing more by itself; his own press that goes through ends it.
        answer = "{\"error\":{\"code\":8,\"message\":\"Unauthorized\"}}";
        await svc3.CheckFindsAsync(tab3, [InPersonFind("b2")]);
        Check($"F5 + M1 the gap given back after a refusal: the next find is tried, signed out read, the tab paused - \"{hits[^1].Travel}\" / paused: {tab3.AutoPaused}",
            sent.Count == 2 && hits[^1].Travel.StartsWith("not whispered: signed out of the trade site - sign in again on the Item search page", StringComparison.Ordinal)
            && tab3.AutoPaused == "signed out of the trade site - sign in again on the Item search page");
        await svc3.CheckFindsAsync(tab3, [InPersonFind("b3"), Parse(Buyout("b4", "exalted", ""))]);
        Check($"M1 paused: no request for the next in person or buyout find (requests {sent.Count}) - \"{hits[^2].Travel}\" / \"{hits[^1].Travel}\"",
            sent.Count == 2 && hits[^2].Travel.StartsWith("not whispered by itself: automatic actions are paused on this tab", StringComparison.Ordinal)
            && hits[^1].Travel.StartsWith("not travelled: automatic actions are paused on this tab", StringComparison.Ordinal) && !hits[^2].WhisperTrouble);
        answer = "{\"success\":true}";
        var pressed = await svc3.WhisperNowAsync(hits[^2]);
        Check($"M1 his own Whisper that goes through ends the pause - \"{pressed}\", paused: {tab3.AutoPaused ?? "no"}", pressed.StartsWith("whispered", StringComparison.Ordinal) && tab3.AutoPaused is null);
        // M1 for a travel, and the game not running; ending a pause by switching Auto travel.
        answer = "{\"error\":{\"code\":2,\"message\":\"Your account must be in-game\"}}";
        var tab4 = NewRun();
        var svc4 = Service();
        await svc4.CheckFindsAsync(tab4, [Parse(Buyout("b5", "exalted", ""))]);
        Check($"M1 an automatic travel answered \"must be in-game\" pauses the tab: {tab4.AutoPaused}", tab4.AutoPaused?.StartsWith("the game is not running", StringComparison.Ordinal) == true);
        svc4.SetAutoTravel(tab4, false);
        svc4.SetAutoTravel(tab4, true);
        Check("M1 switching Auto travel off and on ends the pause", tab4.AutoPaused is null);
        var pauseCases = new (int Status, string Body, bool Pauses)[]
        {
            (401, "{\"error\":{\"code\":8,\"message\":\"Unauthorized\"}}", true), (403, "{\"error\":{\"code\":6,\"message\":\"Forbidden\"}}", true),
            (401, "<html>", true), (400, "{\"error\":{\"code\":2,\"message\":\"Your account must be in-game\"}}", true),
            (404, "{\"error\":{\"code\":1,\"message\":\"Item no longer available\"}}", false), (200, "{\"success\":false}", false),
            (429, "{\"error\":{\"code\":3,\"message\":\"Rate limit exceeded\"}}", false), (403, "<html>a browser check</html>", false),
        };
        Check("M1 what pauses: signed out and the game not running only - " + string.Join("; ", pauseCases.Select(p => $"HTTP {p.Status} {(PoE2PriceTool.Live.LiveSearchService.PauseReason(p.Status, p.Body) is null ? "no" : "pause")}")),
            pauseCases.All(p => (PoE2PriceTool.Live.LiveSearchService.PauseReason(p.Status, p.Body) is not null) == p.Pauses));

        // Make offer (D-95, D-96).
        var cur = PoE2PriceTool.Live.LiveSearchService.OfferCurrencies(true);
        var curOff = PoE2PriceTool.Live.LiveSearchService.OfferCurrencies(false);
        Check($"D-96 the offer's currencies, Alchemy in offers on: {string.Join(", ", cur)}", cur.SequenceEqual(["exalted", "divine", "chaos", "alchemy"]));
        Check($"D-96 ... off: {string.Join(", ", curOff)}", curOff.SequenceEqual(["exalted", "divine", "chaos"]));
        var alch = Parse(Buyout("b2", "alch", ""));
        var mirror = Parse(Buyout("b3", "mirror", ""));
        var divine = Parse(Buyout("b4", "divine", ""));
        string Def(PoE2PriceTool.Net.Listing l, bool a) => PoE2PriceTool.Live.LiveSearchService.OfferDefaultCurrency(l, a);
        Check($"the offer starts in the listing's currency when shown: exalted {Def(buyout, true)}, divine {Def(divine, true)}, alch {Def(alch, true)} / with alchemy off {Def(alch, false)}, mirror {Def(mirror, true)}",
            Def(buyout, true) == "exalted" && Def(divine, true) == "divine" && Def(alch, true) == "alchemy" && Def(alch, false) == "exalted" && Def(mirror, true) == "exalted");
        var amounts = new (string Text, double? Value)[]
        {
            ("12", 12), ("2.5", 2.5), ("2,5", 2.5), (" 7 ", 7), ("1,000", 1000), ("12,500,000", 12500000), ("1,00", 1), ("0,004", 0.004), ("0.004", 0.004),
            ("0", null), ("-3", null), ("", null), ("abc", null), ("NaN", null), ("Infinity", null), ("1,000.5", null), ("0.0004", null), ("1,0,0", null),
        };
        string Read(string t) => PoE2PriceTool.Live.LiveSearchService.TryOfferAmount(t, out var v) ? PoE2PriceTool.Live.LiveSearchService.OfferAmountText(v) : "off";
        var amountsRight = amounts.All(a => Read(a.Text) == (a.Value is { } v ? PoE2PriceTool.Live.LiveSearchService.OfferAmountText(v) : "off"));
        Check("M5 the amount rules (Send on only for a number above 0; the amount as written): " + string.Join(", ", amounts.Select(a => $"\"{a.Text}\" {Read(a.Text)}")), amountsRight);
        Check("M5 no rounding: 0.004 is written 0.004, 1000 as 1000, 2.50 as 2.5",
            PoE2PriceTool.Live.LiveSearchService.OfferAmountText(0.004) == "0.004" && PoE2PriceTool.Live.LiveSearchService.OfferAmountText(1000) == "1000" && PoE2PriceTool.Live.LiveSearchService.OfferAmountText(2.50) == "2.5");
        var nameless = Parse(Buyout("b9", "exalted", "").Replace("\"lastCharacterName\":\"MadeUpMerchantChar\",", ""));
        var namelessHit = Hit(nameless, "");
        svc3.NoteOffer(namelessHit);
        Check($"M3 no character name: the text has no @name and the card says so - \"{PoE2PriceTool.Live.LiveSearchService.OfferText(nameless, 5, "exalted")}\" / \"{namelessHit.Offer}\"",
            nameless.SellerCharacter.Length == 0 && PoE2PriceTool.Live.LiveSearchService.OfferText(nameless, 5, "exalted").StartsWith("Hi,", StringComparison.Ordinal)
            && namelessHit.Offer.Contains(PoE2PriceTool.Live.LiveSearchService.OfferNoCharacter));
        var text = PoE2PriceTool.Live.LiveSearchService.OfferText(buyout, 12, "exalted");
        Check("the offer's text: " + text, text == "@MadeUpMerchantChar Hi, I want to buy your Storm Loop Sapphire Ring (stash tab \"shop\", position left 3, top 9). Would you take 12 exalted?");
        Check("the offer's text is not taken for a copied item", !PoE2PriceTool.Clipboard.CopiedItemParser.LooksLikeItem(text));
        var offerHit = Hit(buyout, "auto travel is off - press Travel to hideout");
        svc3.NoteOffer(offerHit);
        Check($"copied, the seller offline (the site cannot send an offer - always copied): \"{offerHit.Offer}\"",
            offerHit.Offer.StartsWith("offer copied - paste it in the game's chat", StringComparison.Ordinal) && offerHit.Offer.Contains("may not reach them") && !offerHit.Offer.Contains("sent"));
        var onlineBuy = Parse(Buyout("b5", "exalted", "").Replace("\"online\":null", "\"online\":{\"league\":\"Standard\"}"));
        var onlineHit = Hit(onlineBuy, "");
        svc3.NoteOffer(onlineHit);
        svc3.NoteOffer(Hit(buyout, ""), "the clipboard was busy");
        var notCopied = Hit(buyout, "");
        svc3.NoteOffer(notCopied, "the clipboard was busy");
        Check($"copied, the seller online: \"{onlineHit.Offer}\"; not copied: \"{notCopied.Offer}\"",
            !onlineHit.Offer.Contains("may not reach") && notCopied.Offer.StartsWith("offer not copied", StringComparison.Ordinal));
        var personHit = Hit(online, "");
        svc3.NoteOffer(personHit);
        Check("D-94 / D-95 an in person find has no Make offer (nothing noted)", personHit.Offer.Length == 0);

        // Round 49 (Dillon 12-15: "can we put buttons on the listings here for travel to hideout and direct whisper?"): a price check listing's Travel to
        // hideout and Whisper (ListingActionAsync) - the listing as the anonymous price search has it (no tokens), fetched again signed in (stood in here:
        // no trade-site request), then the whisper endpoint (stood in).
        var fetched = new List<string>();
        List<PoE2PriceTool.Net.Listing> fetchAnswer = [];
        PoE2PriceTool.Live.LiveSearchService PriceService(bool signedIn = true) => new(eng)
        {
            SaveChanges = false, Session = () => Task.FromResult<string?>(signedIn ? "POESESSID=stand-in-session" : null),
            WhisperEndpointStandIn = body => { sent.Add(body); return Task.FromResult((200, answer)); },
            FetchStandIn = url => { fetched.Add(url); return Task.FromResult(fetchAnswer); },
        };
        PoE2PriceTool.Net.Listing Anonymous(PoE2PriceTool.Net.Listing l) => new() { Id = l.Id, Item = l.Item, Price = l.Price };
        async Task<(string Text, string? Copy, int Sent)> Press(PoE2PriceTool.Net.Listing l, List<PoE2PriceTool.Net.Listing> site, bool travel, string search = "made-up-search", bool signedIn = true)
        {
            sent.Clear();
            fetchAnswer = site;
            var (said, copy) = await PriceService(signedIn).ListingActionAsync(search, Anonymous(l), travel);
            return (said, copy, sent.Count);
        }
        answer = "{\"success\":true}";
        var r1 = await Press(buyout, [buyout], travel: true);
        Check($"R49 Travel on an instant buyout listing: fetched signed in ({fetched[^1]}), the travel sent with its hideout token ({r1.Sent}) - \"{r1.Text}\"",
            fetched[^1].EndsWith("/api/trade2/fetch/b1?query=made-up-search", StringComparison.Ordinal) && r1.Sent == 1 && sent[0].Contains("made.up.hideouttoken")
            && r1.Text.StartsWith("travelling", StringComparison.Ordinal) && r1.Copy is null);
        var r2 = await Press(online, [online], travel: true);
        Check($"R49 Travel on an in person listing sends nothing and names Whisper ({r2.Sent}) - \"{r2.Text}\"", r2.Sent == 0 && r2.Text.StartsWith("no Travel to Hideout on this listing: it is in person - press Whisper", StringComparison.Ordinal));
        var r3 = await Press(online, [online], travel: false);
        Check($"R49 Whisper on an in person listing, the seller online: the Direct Whisper sent with its token ({r3.Sent}) - \"{r3.Text}\"",
            r3.Sent == 1 && sent[0].Contains("made.up.whisper.one") && r3.Text.StartsWith("whispered", StringComparison.Ordinal) && r3.Copy is null);
        var r4 = await Press(buyout, [buyout], travel: false);
        Check($"R49 Whisper on an instant buyout listing sends nothing and names Travel ({r4.Sent}) - \"{r4.Text}\"", r4.Sent == 0 && r4.Text.StartsWith("no whisper on this listing: it is an instant buyout - press Travel to hideout", StringComparison.Ordinal));
        var r5 = await Press(offline, [offline], travel: false);
        Check($"R49 Whisper, the seller offline: nothing sent, the whisper text handed back to copy ({r5.Sent}) - \"{r5.Text}\"",
            r5.Sent == 0 && r5.Copy == offline.Whisper && r5.Text.StartsWith("whisper copied - the seller is offline", StringComparison.Ordinal));
        answer = "{\"error\":{\"code\":2,\"message\":\"Your account must be in-game\"}}";
        var r6 = await Press(online, [online], travel: false);
        Check($"R49 a refused Direct Whisper: the reason, and the whisper handed back to copy ({r6.Sent}) - \"{r6.Text}\"",
            r6.Sent == 1 && r6.Copy == online.Whisper && r6.Text.Contains("refused") && r6.Text.EndsWith("whisper copied instead: paste it in the game's chat", StringComparison.Ordinal));
        answer = "{\"success\":true}";
        var r7 = await Press(buyout, [], travel: true);
        Check($"R49 a listing the site no longer has: gone, nothing sent ({r7.Sent}) - \"{r7.Text}\"", r7.Sent == 0 && r7.Text.StartsWith("gone:", StringComparison.Ordinal));
        var fetchedBefore = fetched.Count;
        var r8 = await Press(buyout, [buyout], travel: true, signedIn: false);
        Check($"R49 not signed in: no fetch, nothing sent ({fetched.Count - fetchedBefore}, {r8.Sent}) - \"{r8.Text}\"", fetched.Count == fetchedBefore && r8.Sent == 0 && r8.Text == "not travelled: no session - sign in on the Item search page");
        var r9 = await Press(buyout, [buyout], travel: false, search: "");
        Check($"R49 a price with no trade search: no fetch, nothing sent - \"{r9.Text}\"", fetched.Count == fetchedBefore && r9.Sent == 0 && r9.Text.StartsWith("not whispered: this price has no trade search", StringComparison.Ordinal));

        // Round 106 (Dillon 12-22: "These items are available and I'm buying them, but the travel to hideout button's not working anymore."): a live
        // find's Travel fetches the listing again signed in and travels with that fetch's token; an in-demand yes goes with a token fetched again.
        // Stand-ins only: no trade-site request.
        var liveTab = new PoE2PriceTool.Live.LiveRun { Spec = new PoE2PriceTool.Live.LiveSearchSpec { Name = "check", SearchId = "made-up-live", AutoTravel = false } };
        var liveAnswers = new Queue<string>();
        var liveFetched = new List<string>();
        var liveHasIt = true;
        PoE2PriceTool.Live.LiveSearchService LiveService() => new(eng)
        {
            SaveChanges = false, Session = () => Task.FromResult<string?>("POESESSID=stand-in-session"),
            WhisperEndpointStandIn = body => { sent.Add(body); return Task.FromResult((200, liveAnswers.Count > 0 ? liveAnswers.Dequeue() : "{\"success\":true}")); },
            FetchStandIn = url =>
            {
                liveFetched.Add(url);
                var now = new List<PoE2PriceTool.Net.Listing>();
                if (liveHasIt) now.Add(Parse(Buyout("b1", "exalted", "").Replace("made.up.hideouttoken", "made.up.fresh" + liveFetched.Count)));
                return Task.FromResult(now);
            },
        };
        PoE2PriceTool.Live.LiveHit LiveFind(PoE2PriceTool.Live.LiveRun tab) => new(tab, buyout, DateTime.Now, "auto travel is off - press Travel to hideout");
        sent.Clear();
        var t106a = await LiveService().TravelNowAsync(LiveFind(liveTab));
        Check($"R106 a live find's Travel: fetched again signed in ({string.Join(" | ", liveFetched)}), the travel sent with that fetch's token, not the find's ({string.Join(" | ", sent)}) - \"{t106a}\"",
            liveFetched.Count == 1 && liveFetched[0].EndsWith("/api/trade2/fetch/b1?query=made-up-live", StringComparison.Ordinal) && sent.Count == 1
            && sent[0].Contains("made.up.fresh1") && !sent[0].Contains("made.up.hideouttoken") && t106a.StartsWith("travelling", StringComparison.Ordinal));
        sent.Clear(); liveFetched.Clear(); liveHasIt = false;
        var t106b = await LiveService().TravelNowAsync(LiveFind(liveTab));
        Check($"R106 a live find the site no longer has: gone, no travel sent ({liveFetched.Count} fetch, {sent.Count} sent) - \"{t106b}\"",
            liveFetched.Count == 1 && sent.Count == 0 && t106b.StartsWith("gone:", StringComparison.Ordinal));
        // Round 112 (Dillon 12-23 22:40: "very frequently now I'm getting just travel refused, resource not found item"): the yes to "in demand" as the
        // site's own button sends it (VERIFIED 12-23 from the site's code) - the same token, with "continue" set to the value the in-demand answer gave,
        // and no fetch before it; answered "in demand" again, yes again with the newest value (Dillon 12-06 17:16: "then it should do it again"), at
        // most 3 yeses.
        sent.Clear(); liveFetched.Clear(); liveHasIt = true;
        liveAnswers.Enqueue("{\"success\":false,\"continue\":\"made.up.continue\"}");
        var t112a = await LiveService().TravelNowAsync(LiveFind(liveTab));
        Check($"R112 in demand: the yes goes with the same token and the site's continue value, no fetch before it ({liveFetched.Count} fetch; sent {string.Join(" | ", sent)}) - \"{t112a}\"",
            liveFetched.Count == 1 && sent.Count == 2 && sent[0] == "{\"token\":\"made.up.fresh1\"}"
            && sent[1] == "{\"token\":\"made.up.fresh1\",\"continue\":\"made.up.continue\"}" && t112a.StartsWith("travelling", StringComparison.Ordinal));
        sent.Clear(); liveFetched.Clear();
        liveAnswers.Enqueue("{\"success\": false}");
        var t112b = await LiveService().TravelNowAsync(LiveFind(liveTab));
        Check($"R112 in demand with no continue value: the yes is the token alone again, as the site's button sends it ({liveFetched.Count} fetch; sent {string.Join(" | ", sent)}) - \"{t112b}\"",
            liveFetched.Count == 1 && sent.Count == 2 && sent[1] == "{\"token\":\"made.up.fresh1\"}" && t112b.StartsWith("travelling", StringComparison.Ordinal));
        sent.Clear(); liveFetched.Clear();
        liveAnswers.Enqueue("{\"success\":false,\"continue\":\"made.up.c1\"}");
        liveAnswers.Enqueue("{\"success\":false,\"continue\":\"made.up.c2\"}");
        var t112c = await LiveService().TravelNowAsync(LiveFind(liveTab));
        Check($"R112 in demand again after the yes: yes again with the newest value ({string.Join(" | ", sent)}) - \"{t112c}\"",
            sent.Count == 3 && sent[1].EndsWith("\"continue\":\"made.up.c1\"}", StringComparison.Ordinal) && sent[2].EndsWith("\"continue\":\"made.up.c2\"}", StringComparison.Ordinal)
            && t112c.StartsWith("travelling to the seller's hideout (the item was in demand: the tool said yes 2 times)", StringComparison.Ordinal));
        sent.Clear(); liveFetched.Clear();
        for (var i = 1; i <= 4; i++) liveAnswers.Enqueue("{\"success\":false,\"continue\":\"made.up.c" + i + "\"}");
        var t112d = await LiveService().TravelNowAsync(LiveFind(liveTab));
        Check($"R112 in demand every time: {PoE2PriceTool.Live.LiveSearchService.InDemandYeses} yeses at most, then refused ({sent.Count} sent) - \"{t112d}\"",
            sent.Count == 1 + PoE2PriceTool.Live.LiveSearchService.InDemandYeses && liveAnswers.Count == 0
            && t112d.StartsWith("travel refused: the site still answered \"in demand\" after 3 yeses", StringComparison.Ordinal));
        liveAnswers.Clear(); sent.Clear(); liveFetched.Clear();
        string? Cont(string t) => PoE2PriceTool.Live.LiveSearchService.ContinueOf(t);
        var contCases = new (string Text, string? Expect)[]
        {
            ("{\"success\":false}", null), ("{\"success\":false,\"continue\":null}", null), ("{\"success\":false,\"continue\":\"\"}", null),
            ("{\"success\":false,\"continue\":0}", null), ("{\"success\":false,\"continue\":false}", null), ("<html>", null), ("", null),
            ("{\"success\":false,\"continue\":\"abc\"}", "\"abc\""), ("{\"success\":false,\"continue\":12}", "12"), ("{\"success\":false,\"continue\":true}", "true"),
            ("{\"success\":false,\"continue\":{\"a\":1}}", "{\"a\":1}"),
        };
        Check("R112 the continue value read as the site's button reads it (only a truthy one is sent back): " + string.Join(", ", contCases.Select(c => $"{(c.Text.Length > 0 ? c.Text : "(empty)")} -> {Cont(c.Text) ?? "none"}")),
            contCases.All(c => Cont(c.Text) == c.Expect));
        Check($"R112 the request bodies: {PoE2PriceTool.Live.LiveSearchService.TravelBody("t.1", null)} / {PoE2PriceTool.Live.LiveSearchService.TravelBody("t.1", "\"abc\"")} / {PoE2PriceTool.Live.LiveSearchService.TravelBody("t.1", "12")}",
            PoE2PriceTool.Live.LiveSearchService.TravelBody("t.1", null) == "{\"token\":\"t.1\"}"
            && PoE2PriceTool.Live.LiveSearchService.TravelBody("t.1", "\"abc\"") == "{\"token\":\"t.1\",\"continue\":\"abc\"}"
            && PoE2PriceTool.Live.LiveSearchService.TravelBody("t.1", "12") == "{\"token\":\"t.1\",\"continue\":12}");
        // Round 112 (Dillon 12-23 22:46: "I don't know if that's fixable, but the real live search is faster."): the log line of a live message's finds.
        var heard = new DateTime(2026, 12, 23, 22, 45, 7, DateTimeKind.Utc);
        var listed = Parse(Buyout("t1", "exalted", "").Replace("\"listing\":{", "\"listing\":{\"indexed\":\"2026-12-23T22:45:04Z\","));
        var noTime = Parse(Buyout("t2", "exalted", ""));
        var times = PoE2PriceTool.Live.LiveSearchService.FindTimes([listed, noTime], heard, 812, 300);
        Check($"R112 + R113 the find times line: {times}",
            times == $"2 finds - the site's message at {heard.ToLocalTime():HH:mm:ss.fff}, fetched in 812 ms (300 ms waiting for the request limiter, 512 ms for the site's answer); "
                + $"{listed.Item.DisplayName} listed {heard.AddSeconds(-3).ToLocalTime():HH:mm:ss} (3 s before the message); {noTime.Item.DisplayName} (no listed time)"
            && !times.Contains("MadeUp", StringComparison.Ordinal));
        // Round 113 (Dillon 12-23: "I'm still hearing the ding of a real live search before I'm seeing it show up in the app."): the trade page's own
        // live search times, read from made-up browser network events (PageTimes) - no browser, no request.
        var pageTimes = new PoE2PriceTool.Live.PageTimes(id => id == "made-up-live" ? "check" : null, () => false);
        var t0 = new DateTime(2026, 12, 23, 15, 45, 7, DateTimeKind.Local);
        var p0 = pageTimes.FrameReceived("""{"requestId":"w0","timestamp":100.0,"response":{"payloadData":"{\"result\":\"made.up.jwt\",\"count\":1}"}}""", t0);
        Check($"R113 a page message before any request is seen: the app's clock, said so - {p0}",
            p0 == "Trade page (the app's browser): live message for a live search it opened before the app watched at 15:45:07.000 (the app's clock: no request seen yet) - its ding; 1 find");
        var wall = (new DateTimeOffset(t0.AddSeconds(-1)).ToUnixTimeMilliseconds() / 1000.0).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        pageTimes.RequestSent($$$"""{"requestId":"r0","timestamp":99.0,"wallTime":{{{wall}}},"request":{"url":"https://www.pathofexile.com/made/up/picture.png"}}""", t0);
        pageTimes.SocketCreated("""{"requestId":"w1","url":"wss://www.pathofexile.com/api/trade2/live/poe2/Standard/made-up-live"}""");
        var p1 = pageTimes.FrameReceived("""{"requestId":"w1","timestamp":100.25,"response":{"payloadData":"{\"result\":\"made.up.jwt\",\"count\":2}"}}""", t0.AddSeconds(2));
        Check($"R113 a page message on a socket the app saw open: the browser's own time, the search's name - {p1}",
            p1 == "Trade page (the app's browser): live message for \"check\" (the app runs this search too) at 15:45:07.250 - its ding; 2 finds");
        pageTimes.RequestSent("""{"requestId":"r1","timestamp":100.30,"request":{"url":"https://www.pathofexile.com/api/trade2/fetch/made.up.jwt?query=made-up-live"}}""", t0.AddSeconds(2));
        var p2 = pageTimes.RequestEnded("""{"requestId":"r1","timestamp":101.10,"encodedDataLength":900}""", t0.AddSeconds(3));
        Check($"R113 the page's fetch just after its message: timed - {p2}",
            p2 == "Trade page (the app's browser): its fetch of the find answered at 15:45:08.100, 800 ms after it went out at 15:45:07.300");
        pageTimes.RequestSent("""{"requestId":"r2","timestamp":160.0,"request":{"url":"https://www.pathofexile.com/api/trade2/fetch/a,b?query=made-up-other"}}""", t0.AddSeconds(62));
        var p3 = pageTimes.RequestEnded("""{"requestId":"r2","timestamp":160.5}""", t0.AddSeconds(63));
        var p4 = pageTimes.FrameReceived("""{"requestId":"w1","timestamp":161.0,"response":{"payloadData":"{\"auth\":true}"}}""", t0.AddSeconds(63));
        Check($"R113 a fetch a minute after the last message and the sign-in message give no line ({p3 ?? "none"}, {p4 ?? "none"})", p3 is null && p4 is null);
        Check("R113 no line holds the message's token or an address", new[] { p0, p1, p2 }.All(p => p is not null && !p.Contains("made.up.jwt") && !p.Contains("https:") && !p.Contains("wss:")));
        var noSearch = new PoE2PriceTool.Live.LiveRun { Spec = new PoE2PriceTool.Live.LiveSearchSpec { Name = "check", AutoTravel = false } };
        var t106e = await LiveService().TravelNowAsync(LiveFind(noSearch));
        Check($"R106 a find whose tab has no search id travels with its own token, no fetch ({liveFetched.Count}, {string.Join(" | ", sent)}) - \"{t106e}\"",
            liveFetched.Count == 0 && sent.Count == 1 && sent[0].Contains("made.up.hideouttoken") && t106e.StartsWith("travelling", StringComparison.Ordinal));
        // The price check's press, in demand (round 112): fetched once, the yes with the same token and the site's continue value (a number here).
        sent.Clear(); fetched.Clear();
        answer = "{\"success\":true}";
        var pcFetches = 0;
        var pcService = new PoE2PriceTool.Live.LiveSearchService(eng)
        {
            SaveChanges = false, Session = () => Task.FromResult<string?>("POESESSID=stand-in-session"),
            WhisperEndpointStandIn = body => { sent.Add(body); return Task.FromResult((200, sent.Count == 1 ? "{\"success\":false,\"continue\":7}" : "{\"success\":true}")); },
            FetchStandIn = url => { fetched.Add(url); pcFetches++; return Task.FromResult(new List<PoE2PriceTool.Net.Listing> { Parse(Buyout("b1", "exalted", "").Replace("made.up.hideouttoken", "made.up.pc" + pcFetches)) }); },
        };
        var (t112f, _) = await pcService.ListingActionAsync("made-up-search", Anonymous(buyout), travel: true);
        Check($"R112 a price check listing in demand: fetched once ({string.Join(" | ", fetched)}), the yes with the same token and the site's value ({string.Join(" | ", sent)}) - \"{t112f}\"",
            fetched.Count == 1 && fetched[0].EndsWith("/api/trade2/fetch/b1?query=made-up-search", StringComparison.Ordinal) && sent.Count == 2
            && sent[0] == "{\"token\":\"made.up.pc1\"}" && sent[1] == "{\"token\":\"made.up.pc1\",\"continue\":7}" && t112f.StartsWith("travelling", StringComparison.Ordinal));
        return n;
    }
    return wrong == 0 ? 0 : 1;
}
// The Item searches' kept searches (config/kept-searches.json, KeptSearchStore) in a folder of their own in Windows' temp folder: kept, kept across a
// reload, renamed, one taken out, cleared; an old config without the file or without the key; a file with a mistake never written over. No engine, no
// request, his config never touched.
if (cmd == "kept-check")
{
    var dir = Path.Combine(Path.GetTempPath(), "PoE2PriceTool-kept-check-" + Guid.NewGuid().ToString("N"));
    Directory.CreateDirectory(dir);
    var file = Path.Combine(dir, PoE2PriceTool.Live.KeptSearchStore.FileName);
    var bad = 0;
    void Check(string what, bool ok)
    {
        if (!ok) bad++;
        Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}");
    }
    try
    {
        var old = new PoE2PriceTool.Live.KeptSearchStore(file);
        old.Load();
        Check("an old config (no kept-searches.json): none kept, no mistake, no file made", old.Searches.Count == 0 && old.LoadError is null && !File.Exists(file));
        File.WriteAllText(file, "{ \"other\": 1 }");
        old.Load();
        Check("a file without the \"searches\" key: none kept, no mistake", old.Searches.Count == 0 && old.LoadError is null);
        File.Delete(file);

        var s = new PoE2PriceTool.Live.KeptSearchStore(file);
        s.Load();
        var changes = 0;
        s.Changed += () => changes++;
        var a = s.Keep("Standard", "AAAAAfixture1", "", "page");
        var b = s.Keep("Standard", "BBBBBfixture2", "Rings for later", "price check");
        var again = s.Keep("Standard", "AAAAAfixture1", "Named the second time", "page");
        Check($"two kept, newest first, the second sighting the same entry given his name: {string.Join(", ", s.Searches.Select(k => $"{k.SearchId} \"{k.Name}\""))}",
            s.Searches.Count == 2 && s.Searches[0] == b && s.Searches[1] == a && ReferenceEquals(a, again) && a!.Name == "Named the second time" && changes == 3);
        Check("the same id in another league is another search", s.Keep("Hardcore", "AAAAAfixture1", "", "page") is { } other && other != a && s.Searches.Count == 3);
        Check("an empty id or league is not kept", s.Keep("Standard", "", "x", "page") is null && s.Keep("", "CCCCCfixture3", "x", "page") is null && s.Searches.Count == 3);
        var text = File.ReadAllText(file);
        Check("the file holds name, league, searchId, keptUtc, from and the link", text.Contains("\"searchId\": \"BBBBBfixture2\"") && text.Contains("\"from\": \"price check\"")
            && text.Contains("\"link\": \"https://www.pathofexile.com/trade2/search/poe2/Standard/BBBBBfixture2\"") && text.Contains("\"keptUtc\""));

        var r = new PoE2PriceTool.Live.KeptSearchStore(file);
        r.Load();
        Check($"kept across a reload (a restart): {r.Searches.Count} in the same order, names kept",
            r.Searches.Count == 3 && r.Searches[0].League == "Hardcore" && r.Searches[1].SearchId == "BBBBBfixture2" && r.Searches[1].Name == "Rings for later"
            && r.Searches[2].Name == "Named the second time" && r.Searches[1].KeptUtc == b!.KeptUtc);
        r.Rename(r.Searches[1], "Rings, renamed");
        r.Forget(r.Searches[0]);
        var r2 = new PoE2PriceTool.Live.KeptSearchStore(file);
        r2.Load();
        Check("a rename and one taken out (its x) kept across a reload", r2.Searches.Count == 2 && r2.Searches[0].Name == "Rings, renamed");
        var cleared = r2.Clear();
        var r3 = new PoE2PriceTool.Live.KeptSearchStore(file);
        r3.Load();
        Check($"Clear: {cleared} taken out, none after a reload, the file still there and readable", cleared == 2 && r2.Searches.Count == 0 && r3.Searches.Count == 0
            && r3.LoadError is null && File.Exists(file));

        var check = new PoE2PriceTool.Live.KeptSearchStore(file) { SaveChanges = false };
        check.Load();
        check.Keep("Standard", "DDDDDfixture4", "", "page");
        var r4 = new PoE2PriceTool.Live.KeptSearchStore(file);
        r4.Load();
        Check("a check run's store (SaveChanges off) writes nothing", check.Searches.Count == 1 && r4.Searches.Count == 0);

        // The fresh check's fixes: a typed name and the app's name (✎ only for his), a hand-edited null name, a file that cannot be read (locked).
        File.Delete(file);
        var n1 = new PoE2PriceTool.Live.KeptSearchStore(file);
        n1.Load();
        var saveName = n1.Keep("Standard", "FFFFFfixture6", "Storm Visage - normalized", "price check");
        var typedName = n1.Keep("Standard", "GGGGGfixture7", "my rings", "page", typed: true);
        var later = n1.Keep("Standard", "HHHHHfixture8", "", "page");
        n1.Rename(later!, "renamed by him");
        var n2 = new PoE2PriceTool.Live.KeptSearchStore(file);
        n2.Load();
        Check("the app's Save name is not his (no ✎), a typed or pencil name is, across a reload",
            !n2.Find("Standard", "FFFFFfixture6")!.NameTyped && n2.Find("Standard", "GGGGGfixture7")!.NameTyped && n2.Find("Standard", "HHHHHfixture8")!.NameTyped
            && saveName!.Name == "Storm Visage - normalized" && typedName!.NameTyped);
        File.WriteAllText(file, "{ \"searches\": [ { \"name\": null, \"league\": \"Standard\", \"searchId\": \"IIIIIfixture9\", \"from\": null }, { \"name\": \"x\", \"league\": null, \"searchId\": \"JJJJJfixture10\" } ] }");
        var nul = new PoE2PriceTool.Live.KeptSearchStore(file);
        nul.Load();
        Check("a hand-edited \"name\": null reads as no name; an entry with no league is left out",
            nul.LoadError is null && nul.Searches.Count == 1 && nul.Searches[0].Name == "" && nul.Searches[0].From == "" && !nul.Searches[0].NameTyped);
        var lockedText = File.ReadAllText(file);
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var locked = new PoE2PriceTool.Live.KeptSearchStore(file);
            locked.Load();
            var keptAnyway = locked.Keep("Standard", "KKKKKfixture11", "", "page");
            Check($"a file that cannot be read (locked): no exception, the reason kept as its mistake ({locked.LoadError?.Split('.')[0]}), a keep held in memory only",
                locked.LoadError is not null && locked.Searches.Count == 1 && keptAnyway is not null);
        }
        Check("... and the locked file was never written over", File.ReadAllText(file) == lockedText);

        // 500 kept searches (the fresh check's F5): the file read, a keep (with its write) and a Clear, timed. Ids as long as the site's (about 600 characters).
        var big = new PoE2PriceTool.Live.KeptSearchList();
        var pad = new string('A', 590);
        for (var i = 0; i < 500; i++)
            big.Searches.Add(new PoE2PriceTool.Live.KeptSearch { Name = i % 7 == 0 ? $"kept {i}" : "", NameTyped = i % 7 == 0, League = "Standard", SearchId = $"H4sI{pad}{i:D5}", KeptUtc = DateTime.UtcNow.AddMinutes(-i), From = "page" });
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(big, PoE2PriceTool.Config.ConfigStore.Options));
        var sizeKb = new FileInfo(file).Length / 1024.0;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var b5 = new PoE2PriceTool.Live.KeptSearchStore(file);
        b5.Load();
        var loadMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        b5.Keep("Standard", "H4sI-timing-new", "", "page");
        var keepMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        for (var i = 0; i < 20; i++) b5.Find("Standard", $"H4sI{pad}{i * 25:D5}");
        var findMs = sw.Elapsed.TotalMilliseconds / 20;
        sw.Restart();
        var b5c = b5.Clear();
        var clearMs = sw.Elapsed.TotalMilliseconds;
        Check($"500 kept ({sizeKb:0} KB file): read {loadMs:0.0} ms (first in this process), a keep with its write {keepMs:0.0} ms, a find {findMs:0.000} ms, Clear of {b5c} {clearMs:0.0} ms",
            b5c == 501 && loadMs < 2000 && keepMs < 2000);
        var b6 = new PoE2PriceTool.Live.KeptSearchStore(file);
        File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(big, PoE2PriceTool.Config.ConfigStore.Options));
        sw.Restart();
        b6.Load();
        Console.WriteLine($"      (a second read of the 500, warm: {sw.Elapsed.TotalMilliseconds:0.0} ms)");

        File.WriteAllText(file, "{ \"searches\": [ { \"name\": \"broken\", ");
        var m = new PoE2PriceTool.Live.KeptSearchStore(file);
        m.Load();
        m.Keep("Standard", "EEEEEfixture5", "", "page");
        m.Clear();
        Check($"a file with a mistake: nothing loaded, the mistake said, the file never written over ({m.LoadError?.Split('.')[0]})",
            m.LoadError is not null && File.ReadAllText(file) == "{ \"searches\": [ { \"name\": \"broken\", ");
    }
    finally { Directory.Delete(dir, recursive: true); }
    Console.WriteLine(bad == 0 ? "kept-check: all OK" : $"kept-check: {bad} WRONG");
    return bad == 0 ? 0 : 1;
}

// Round 116: the bones' odds and the weights shown, on made-up numbers (BoneOddsCheck.cs); reads no file, sends no request.
if (cmd == "bone-odds-check") return BoneOddsCheck.Run();

// Round 114: the Buy maps page's fetching (MapBuyer.MoreAsync's steps) on made-up listings - no request is sent: how many fetches a Search press and a
// Show more press make, which of them are automatic (after the press's first: the monitors' share), and that the fetching stops without room.
if (cmd == "buy-fetch-check")
{
    var bad = 0;
    void Check(string what, bool ok) { if (!ok) bad++; Console.WriteLine($"{(ok ? "OK   " : "WRONG")} {what}"); }
    const string mine = "YourAccount#0000";
    static PoE2PriceTool.Net.Listing Made(string id) => new() { Id = id, Account = id == "id005" ? mine : "MadeUpSeller", Item = new PoE2PriceTool.Net.TradeItem() };
    static int Num(PoE2PriceTool.Net.Listing l) => int.Parse(l.Id[2..], System.Globalization.CultureInfo.InvariantCulture);
    var calls = new List<(int Count, bool Extra)>();
    var room = true;
    Task<List<PoE2PriceTool.Net.Listing>?> Fetch(List<string> ids, bool extra, CancellationToken _)
    {
        if (extra && !room) return Task.FromResult<List<PoE2PriceTool.Net.Listing>?>(null);
        calls.Add((ids.Count, extra));
        return Task.FromResult<List<PoE2PriceTool.Net.Listing>?>(ids.Select(Made).ToList());
    }
    PoE2PriceTool.Pricing.BuyResult Result(int ids, Func<PoE2PriceTool.Net.Listing, bool>? keep) =>
        new("Standard", new PoE2PriceTool.Net.SearchResult("made-up-search", 10000, Enumerable.Range(0, ids).Select(i => $"id{i:D3}").ToList()), []) { Keep = keep };
    string Calls() => string.Join(" ", calls.Select(c => $"{c.Count}{(c.Extra ? " auto" : "")}"));
    async Task Press(PoE2PriceTool.Pricing.BuyResult r) { calls.Clear(); await PoE2PriceTool.Pricing.MapBuyer.MoreAsync(r, mine, Fetch, default); }

    Check($"the page's numbers: {PoE2PriceTool.Pricing.MapBuyer.FetchEach} a fetch, until {PoE2PriceTool.Pricing.MapBuyer.ShowAtLeast} show or {PoE2PriceTool.Pricing.MapBuyer.FetchAtMost} are fetched",
        PoE2PriceTool.Pricing.MapBuyer.FetchEach == 10 && PoE2PriceTool.Pricing.MapBuyer.ShowAtLeast == 10 && PoE2PriceTool.Pricing.MapBuyer.FetchAtMost == 40);
    var plain = Result(100, null);
    await Press(plain);
    Check($"a Search press, every hit counted by the site: one fetch of 10 ({Calls()}); his own listing left out: {plain.Listings.Count} shown of {plain.Fetched}",
        Calls() == "10" && plain.Fetched == 10 && plain.Listings.Count == 9 && plain.Listings.All(l => l.Account != mine));
    await Press(plain);
    Check($"Show more: one fetch of 10 more ({Calls()}), {plain.Fetched} fetched", Calls() == "10" && plain.Fetched == 20 && plain.Listings.Count == 19);
    var here = Result(100, l => Num(l) % 4 == 0);
    await Press(here);
    Check($"Item Rarity counted here, 1 listing in 4 has it: 10, then automatic 10s until 10 show ({Calls()}); {here.Listings.Count} shown of {here.Fetched}",
        Calls() == "10 10 auto 10 auto 10 auto" && here.Fetched == 40 && here.Listings.Count == 10);
    var rare = Result(100, l => Num(l) % 20 == 0);
    await Press(rare);
    Check($"a rarer ask, 1 in 20: stops at 40 fetched ({Calls()}); {rare.Listings.Count} shown", Calls() == "10 10 auto 10 auto 10 auto" && rare.Fetched == 40 && rare.Listings.Count == 2);
    room = false;
    var held = Result(100, l => Num(l) % 4 == 0);
    await Press(held);
    Check($"no room in the monitors' share: only the press's own fetch ({Calls()}); {held.Listings.Count} shown of {held.Fetched}, the rest kept for Travel and live finds",
        Calls() == "10" && held.Fetched == 10 && held.Listings.Count == 3);
    // Round 129: the page says when the fetching stopped for the share (his 12-28 "Why does this only show 2 items?").
    Check($"round 129: that press is marked held back ({held.HeldBack}), the earlier ones are not (Item Rarity {here.HeldBack}, the rarer ask {rare.HeldBack}, plain {plain.HeldBack})",
        held.HeldBack && !here.HeldBack && !rare.HeldBack && !plain.HeldBack);
    room = true;
    await Press(held);
    Check($"Show more after that, room back: its first fetch is the press's own, then automatic ({Calls()}); {held.Listings.Count} shown of {held.Fetched}",
        Calls() == "10 10 auto 10 auto 10 auto" && held.Fetched == 50 && held.Listings.Count == 13);
    Check($"round 129: with room back the mark is gone ({held.HeldBack})", !held.HeldBack);
    var shortList = Result(15, l => Num(l) % 20 == 0);
    await Press(shortList);
    Check($"a search with 15 listings: 10, then the last 5, then nothing more to fetch ({Calls()})", Calls() == "10 5 auto" && shortList.Fetched == 15);
    await Press(shortList);
    Check($"Show more at the end: no fetch ({(calls.Count == 0 ? "none" : Calls())})", calls.Count == 0 && shortList.Fetched == 15);
    Console.WriteLine(bad == 0 ? "buy-fetch-check: all OK" : $"buy-fetch-check: {bad} WRONG");
    return bad == 0 ? 0 : 1;
}

// Round 115: the request guard against a made-up slow site in memory (GuardOverlapCheck) - no request leaves the machine; POE2PT_DATA must be a scratch folder.
if (cmd == "guard-overlap-check") return await GuardOverlapCheck.RunAsync();
if (cmd == "iron-sockets-check") return IronSocketsCheck.Run(); // round 115: the sockets the Greater Iron Rune price fills, on made-up items
if (cmd == "made-weapon-check") return MadeWeaponCheck.Run(); // round 115b: a made weapon's damage per second, worked out as Path of Building does
if (cmd == "update-others-check") return UpdateOthersCheck.Run([.. args.Skip(1)]); // round 147: the Update button leaves out the app's own children
if (cmd == "buy-split-check") return await BuySplitCheck.RunAsync(); // round 150: the Waystone search against a made-up site that scores as the real one does

Log.Line += line => { if (line.Contains(" WARN ")) Console.WriteLine(line); };
var e = new Engine();
var progress = new Progress<string>(s => Console.WriteLine("  .. " + s));
await e.StartAsync(progress);
Console.WriteLine($"config: {Paths.ConfigDir}   data: {Paths.DataDir}   league: {e.Settings.League}");
Console.WriteLine($"exchange rates: {e.Rates.All.Count} items, as of {e.Rates.AsOfUtc.ToLocalTime():g}; 1 divine = {e.Rates.DivineEx:0.#} ex");

switch (cmd)
{
    case "header":
        foreach (var name in e.Header.Items)
        {
            var r = e.Rates.ByName(name);
            Console.WriteLine(r is null
                ? $"  {name,-32} no exchange trades in the last 24 h"
                : $"  {name,-32} {e.Format(r.Ex),12}   ({r.Ex:0.####} ex; the {r.Via} market, {r.Units:0} traded over {r.Hours} h to {r.AsOfUtc.ToLocalTime():HH:mm})" +
                  (r.Markets.Count > 1 ? "  each market: " + string.Join(", ", r.Markets.Select(m => $"{m.Via} {e.Format(m.Ex)} ({m.Units:0})")) : ""));
        }
        if (e.Rates.ById(CurrencyRates.DivineId) is { } div)
            Console.WriteLine($"  {"Divine Orb",-32} {div.Ex,9:0.#} ex   (the {div.Via} market, {div.Units:0} traded over {div.Hours} h)");
        break;

    case "tabs":
        {
            var account = args.Length > 1 ? args[1] : e.Settings.AccountName;
            var tabs = await e.Reader.ReadAsync(account, progress);
            await e.Reader.PriceAsync(tabs, new Progress<PricedItem>(_ => { }));
            Console.WriteLine($"notable at or above {e.Format(e.ThresholdEx)}");
            foreach (var t in tabs)
            {
                Console.WriteLine($"TAB {t.Name} ({t.Size}x{t.Size}): {t.Items.Count} items, total {e.Format(t.TotalEx)}, {t.NotableCount} notable");
                foreach (var i in t.Items.Where(i => i.Notable).OrderByDescending(i => i.Price?.Ex))
                    Console.WriteLine($"    {e.Format(i.Price?.Ex),10}  {i.Listing.Item.DisplayName} at ({i.Listing.X},{i.Listing.Y})  [{i.Price?.Kind}: {i.Price?.Detail}]");
            }
            break;
        }

    case "bases":
        foreach (var r in await e.BaseTracker.RefreshAsync())
            Console.WriteLine($"  {r.Base.Name,-48} {e.Format(r.Ex),12}   {r.Listed} listed   {r.Detail}");
        break;

    case "stats":
        foreach (var line in e.Stats.Find(string.Join(' ', args.Skip(1)))) Console.WriteLine("  " + line);
        break;

    case "classes":
        foreach (var (id, text) in e.CategoryOptions) Console.WriteLine($"  {id,-28} {text}");
        break;

    case "modifiers":
        {
            // Every modifier the affix picker offers, with the item classes it rolls on - the list he sorts into his categories (Dillon 12-06 05:09:
            // "Once you put them in there, I'll help you break them into categories"). Written as Markdown to the file given, or data/modifiers.md.
            var file = args.Length > 1 ? args[1] : Paths.Data("modifiers.md");
            var table = e.ModTiers ?? throw new InvalidOperationException("RePoE's mod list is not loaded.");
            var bases = await PoE2PriceTool.Data.EquipmentBases.LoadAsync();
            var all = new Dictionary<string, (PoE2PriceTool.Data.ModFamily Family, SortedSet<string> Classes)>();
            foreach (var g in bases.GroupBy(b => b.ItemClass))
            {
                var perBase = g.Select(b => e.Names.Tags(b.Name) is { } tags ? table.FamiliesFor(tags, b.Name) : null).OfType<IReadOnlyList<PoE2PriceTool.Data.ModFamily>>().ToList();
                foreach (var f in PoE2PriceTool.Data.ModTiers.Union(perBase))
                {
                    var key = $"{f.Kind}|{f.Generation}|{f.TradeText}";
                    if (!all.TryGetValue(key, out var entry)) all[key] = entry = (f, new SortedSet<string>());
                    entry.Classes.Add(g.Key);
                }
            }
            var w = new StringWriter();
            w.WriteLine("# Every modifier the picker offers");
            w.WriteLine();
            w.WriteLine($"From RePoE's game data, {DateTime.Now:yyyy-MM-dd}: {all.Count} modifiers (a modifier = one line, or a hybrid's lines together), each with the item classes it rolls on.");
            w.WriteLine("Not here yet: essence modifiers (the data does not say which items they roll on).");
            foreach (var (title, pick) in new (string, Func<PoE2PriceTool.Data.ModFamily, bool>)[]
                     {
                         ("One-line modifiers", f => f.Kind != PoE2PriceTool.Data.ModKinds.Desecrated && !f.IsHybrid),
                         ("Hybrid modifiers (two or more lines, one slot)", f => f.Kind != PoE2PriceTool.Data.ModKinds.Desecrated && f.IsHybrid),
                         ("Desecrated modifiers", f => f.Kind == PoE2PriceTool.Data.ModKinds.Desecrated),
                     })
                foreach (var side in new[] { "prefix", "suffix" })
                {
                    var rows = all.Values.Where(x => x.Family.Generation == side && pick(x.Family)).OrderBy(x => x.Family.Shown, StringComparer.OrdinalIgnoreCase).ToList();
                    w.WriteLine();
                    w.WriteLine($"## {title} - {side}es ({rows.Count})");
                    w.WriteLine();
                    foreach (var (f, classes) in rows) w.WriteLine($"- {f.Shown}  -  {string.Join(", ", classes)}");
                }
            File.WriteAllText(file, w.ToString());
            Console.WriteLine($"{all.Count} modifiers written to {file}");
            break;
        }

    case "tiers-check":
        {
            // Round 8: every learned entry of data/tiers.json ("League|Class|stat") against RePoE's one-line ladder of that class and stat - a hybrid's
            // line had overwritten the spear's physical damage tier 1. --fix writes the file without ONLY the entries that disagree, after a copy to
            // data/tiers.before-fix.<time>.json (never over an earlier copy); entries that agree, or that RePoE has no one-line family for, stay (his
            // standing rule: no blanket wipes).
            // CLAUDE-CHOICE(tiers-check-ranges): a learned tier agrees when a one-line ladder of the stat on either side has that tier number with that
            // roll range (to 0.01) in the site's numbers (Engine.SiteRange: the tier's text, as listings show it - not RePoE's raw x100 crit, leech per ten
            // thousand, regeneration per minute); item levels are not compared | IMPLIES: an entry with right ranges and a wrong item level stays.
            if (e.ModTiers is null) { Console.WriteLine("no RePoE mod table loaded: nothing checked"); return 1; }
            var fix = args.Skip(1).Contains("--fix");
            // The window keeps its own copy of the table and writes the whole file back on its next Learn, which would undo the fix.
            if (fix && System.Diagnostics.Process.GetProcessesByName("PoE2PriceTool.App").Length > 0)
            {
                Console.WriteLine("NOT FIXED: the window app (PoE2PriceTool.App) is open, and would write its own table back over the fix - close it and run again.");
                return 1;
            }
            static string RollRange(double lo, double hi) => lo == hi ? lo.ToString(CultureInfo.InvariantCulture) : $"{lo.ToString(CultureInfo.InvariantCulture)}-{hi.ToString(CultureInfo.InvariantCulture)}";
            static string SiteText(PoE2PriceTool.Data.ModTiers.Tier t) => Engine.SiteRange(t) is { } r ? RollRange(r.Lo, r.Hi) : "(no number)";
            var entries = e.Tiers.Entries();
            var bad = new List<string>();
            int agree = 0, noFamily = 0;
            foreach (var (key, learned) in entries.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                var parts = key.Split('|');
                if (parts.Length != 3) { noFamily++; Console.WriteLine($"    NOT READ  {key} (not League|Class|stat): kept"); continue; }
                var ladders = await e.OneLineLaddersAsync(parts[1], "", parts[2]);
                if (ladders.Count == 0) { noFamily++; continue; }
                var wrong = learned.Where(kv => !ladders.Values.Any(l => l.FirstOrDefault(t => t.Number == kv.Key) is { } tier && Engine.SiteRange(tier) is { } r
                                                                   && Math.Abs(r.Lo - kv.Value[0]) < 0.01 && Math.Abs(r.Hi - kv.Value[1]) < 0.01))
                    .Select(kv => kv.Key).ToList();
                if (wrong.Count == 0) { agree++; continue; }
                bad.Add(key);
                Console.WriteLine($"DISAGREES {key} ({e.Stats.TextForKey(parts[2]) ?? "?"}): learned tier {string.Join(", ", wrong)} not in RePoE's ladder");
                Console.WriteLine("    learned: " + string.Join("  ", learned.Select(kv => $"T{kv.Key} {RollRange(kv.Value[0], kv.Value[1])}" + (kv.Value.Length > 2 && kv.Value[2] >= 0 ? $" @{kv.Value[2]}" : ""))));
                foreach (var (side, ladder) in ladders)
                    Console.WriteLine($"    RePoE {side}: " + string.Join("  ", ladder.Select(t => $"T{t.Number} {SiteText(t)} @{t.Level}")));
            }
            Console.WriteLine($"TIERS CHECK: {entries.Count} learned entries - {agree} agree with RePoE's one-line ladders, {bad.Count} disagree, {noFamily} have no one-line family in RePoE (kept)");
            if (bad.Count == 0) break;
            if (!fix) { Console.WriteLine("run \"tiers-check --fix\" to take out only the entries that disagree"); break; }
            var backup = Paths.Data($"tiers.before-fix.{DateTime.Now:yyyyMMdd-HHmmss}.json");
            try
            {
                var removed = e.Tiers.RemoveEntries(bad, backup);
                Console.WriteLine($"FIXED: {removed} entries taken out of {Paths.Data("tiers.json")}; the file as it was is in {backup}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"NOT FIXED: {ex.Message}");
                return 1;
            }
            break;
        }

    case "sample":
        {
            var category = args.Length > 1 ? args[1] : "accessory.ring";
            var n = args.Length > 2 ? int.Parse(args[2]) : 5;
            // A third word picks the rarity: rare (the default), magic, normal or any. Dillon 12-05: "For the most part, these are going to be magic items".
            var rarity = args.Length > 3 ? args[3] : "rare";
            // A fourth, a stat as the site writes it ("#% increased Physical Damage"): only items with that line.
            var statId = args.Length > 4 ? e.Stats.ExplicitId(args[4]) ?? throw new ArgumentException($"not a stat on the trade site: {args[4]}") : null;
            var query = new JsonObject
            {
                ["query"] = new JsonObject
                {
                    ["status"] = new JsonObject { ["option"] = "available" },
                    ["filters"] = new JsonObject
                    {
                        ["type_filters"] = new JsonObject
                        {
                            ["filters"] = rarity == "any" ? new JsonObject { ["category"] = new JsonObject { ["option"] = category } } : new JsonObject { ["category"] = new JsonObject { ["option"] = category }, ["rarity"] = new JsonObject { ["option"] = rarity } },
                        },
                    },
                },
                ["sort"] = new JsonObject { ["indexed"] = "desc" },
            };
            // A fifth, the least that stat must have ("150"): the site compares an item's lines of one stat by their sum.
            var statMin = args.Length > 5 ? double.Parse(args[5], System.Globalization.CultureInfo.InvariantCulture) : (double?)null;
            if (statId != null)
            {
                var filter = new JsonObject { ["id"] = statId };
                if (statMin is { } least) filter["value"] = new JsonObject { ["min"] = least };
                ((JsonObject)query["query"]!)["stats"] = new JsonArray(new JsonObject { ["type"] = "and", ["filters"] = new JsonArray(filter) });
            }
            var search = await e.Trade.SearchAsync(e.Settings.League, query);
            var listings = await e.Trade.FetchAsync(search, search.Ids.Take(n));
            foreach (var l in listings)
            {
                e.LearnTiers(l.Item);
                var matched = e.Pricer.Match(l.Item);
                var price = await e.Pricer.PriceAsync(l.Item, default, l.Id);
                Console.WriteLine($"ITEM {l.Item.DisplayName} (ilvl {l.Item.ItemLevel}, class {e.Names.ItemClass(l.Item.BaseType)}), asking {(l.Price is null ? "-" : $"{l.Price.Amount} {l.Price.Currency}")}");
                foreach (var m in l.Item.Mods.Where(m => m.Kind != "enchant"))
                    Console.WriteLine($"    {string.Join("+", m.Tiers.Select(t => t.Tier)),-6} {m.Text}{(m.Kind == "explicit" ? "" : $"  ({m.Kind})")}");
                Console.WriteLine($"    notable: {(matched.Count == 0 ? "none" : string.Join(", ", matched.Affixes.Select(m => $"{m.Text} {NotableMatcher.TierName(m.Tier)} min {m.Floor:0.#}")))}{(matched.CompareDefences ? "" : " (defences not compared)")}");
                Console.WriteLine($"    PRICE {e.Format(price.Ex)}  [{price.Kind}: {price.Detail}]");
            }
            break;
        }

    case "copy":
        {
            // copy <file.txt>: read the file as an item copied in the game, show what was read and price it (as the price check page does).
            var text = File.ReadAllText(args[1]);
            Console.WriteLine($"looks like an item: {PoE2PriceTool.Clipboard.CopiedItemParser.LooksLikeItem(text)}");
            if (PoE2PriceTool.Clipboard.CopiedItemParser.Parse(text) is not { } copied) { Console.WriteLine("not an item: nothing looked up"); break; }
            // Settings' "Merge identical lines" (Dillon 12-06 06:50: "merge identical lines"), as the price check page reads it.
            var read = PoE2PriceTool.Clipboard.CopiedItemReader.ToTradeItem(copied, e, e.Settings.Pricing.MergeIdenticalLines);
            var it = read.Item;
            Console.WriteLine($"ITEM {it.DisplayName} | base {it.BaseType} | class {e.Names.ItemClass(it.BaseType)} | {it.Rarity} | ilvl {it.ItemLevel} | advanced {copied.IsAdvanced} | sockets {it.Sockets} | dps {it.Dps:0.#} pdps {it.Pdps:0.#} edps {it.Edps:0.#} ar {it.Armour} ev {it.Evasion} es {it.EnergyShield}");
            // As the app does since 12-06: every copy (a plain Ctrl+C by each line's value).
            Console.WriteLine($"tiers found: {await PoE2PriceTool.Clipboard.CopiedItemReader.ResolveTiersAsync(it, e, default)}");
            // One row per item line, with the copied lines behind it (a merged line: its parts' game tiers and "merged: 54% + 42%").
            for (var li = 0; li < it.Mods.Count && li < read.Parts.Count; li++)
            {
                var tm = it.Mods[li];
                var parts = read.Parts[li];
                var game = string.Join("+", parts.Select(p => p.Mod.GameTier?.ToString() ?? "-"));
                var merged = parts.Count > 1 ? $"   merged: {PoE2PriceTool.Clipboard.CopiedItemReader.MergeNote(parts)}" : "";
                Console.WriteLine($"    {tm.Kind,-10} {parts[0].Mod.Generation,-6} game T{game,-3} site {string.Join("+", tm.Tiers.Select(t => t.Tier)),-5} {tm.StatId ?? "(no stat)",-28} {tm.Text}{merged}");
            }
            if (read.Unmatched.Count > 0) Console.WriteLine("    unmatched: " + string.Join(" | ", read.Unmatched));
            var asIs = await e.Pricer.PriceAsync(it, default, null, new PriceOptions(AsIs: true));
            var floor = await e.Pricer.PriceAsync(it);
            Console.WriteLine($"    AS IS {e.Format(asIs.Ex)}  [{asIs.Kind}: {asIs.Detail}]");
            Console.WriteLine($"    TIER FLOOR {e.Format(floor.Ex)}  [{floor.Kind}: {floor.Detail}]");
            break;
        }

    case "roundtrip":
        {
            // roundtrip <category> [n]: n live listings written out as the game's advanced copy, read back, and each line's trade stat compared
            // with the listing's own - a check of the copied-item reader on real items (the written text follows the game's format as Exiled
            // Exchange 2 reads it; his own copies check the real one).
            var category = args.Length > 1 ? args[1] : "armour.shield";
            var n = args.Length > 2 ? int.Parse(args[2]) : 5;
            var q = new JsonObject
            {
                ["query"] = new JsonObject
                {
                    ["status"] = new JsonObject { ["option"] = "available" },
                    ["filters"] = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = category }, ["rarity"] = new JsonObject { ["option"] = "nonunique" } } } },
                },
                ["sort"] = new JsonObject { ["indexed"] = "desc" },
            };
            var search = await e.Trade.SearchAsync(e.Settings.League, q);
            int same = 0, differ = 0, missing = 0;
            foreach (var l in await e.Trade.FetchAsync(search, search.Ids.Take(n)))
            {
                var src = l.Item;
                var sb = new System.Text.StringBuilder();
                sb.Append($"Item Class: {e.Names.ItemClass(src.BaseType)}\nRarity: {src.Rarity}\n");
                if (src.Name.Length > 0) sb.Append(src.Name + "\n");
                sb.Append(src.TypeLine + "\n--------\nItem Level: " + src.ItemLevel + "\n--------\n");
                var implicits = src.Mods.Where(m => m.Kind == "implicit").ToList();
                foreach (var m in implicits) sb.Append(m.Text + " (implicit)\n");
                if (implicits.Count > 0) sb.Append("--------\n");
                var runes = src.Mods.Where(m => m.Kind == "rune").ToList();
                foreach (var m in runes) sb.Append(m.Text + " (rune)\n");
                if (runes.Count > 0) sb.Append("--------\n");
                string? header = null;
                foreach (var m in src.Mods.Where(m => m.Kind is "explicit" or "fractured" or "desecrated" or "crafted"))
                {
                    var t = m.Tiers.FirstOrDefault();
                    var h = t is null ? "" : $"{{ {(t.IsPrefix ? "Prefix" : "Suffix")} Modifier \"{t.Name}\" (Tier: {t.Number}) }}";
                    if (h.Length > 0 && h != header) sb.Append(h + "\n");
                    header = h;
                    var line = m.Text;
                    // One number with its tier's range, as the advanced copy writes it: "30(25-34)% increased Armour".
                    if (t is { Min: { } mn, Max: { } mx } && m.Values.Count == 1 && m.Tiers.Count == 1)
                    {
                        var v = m.Values[0].ToString(CultureInfo.InvariantCulture);
                        var at = line.IndexOf(v, StringComparison.Ordinal);
                        if (at >= 0) line = line[..(at + v.Length)] + $"({mn.ToString(CultureInfo.InvariantCulture)}-{mx.ToString(CultureInfo.InvariantCulture)})" + line[(at + v.Length)..];
                    }
                    sb.Append(line + (m.Kind == "explicit" ? "" : $" ({m.Kind})") + "\n");
                }
                var back = PoE2PriceTool.Clipboard.CopiedItemParser.Parse(sb.ToString());
                if (back is null) { Console.WriteLine($"NOT READ BACK: {src.DisplayName}"); missing++; continue; }
                var read = PoE2PriceTool.Clipboard.CopiedItemReader.ToTradeItem(back, e);
                var orig = src.Mods.Where(m => m.Kind is "implicit" or "rune" or "explicit" or "fractured" or "desecrated" or "crafted").ToList();
                Console.WriteLine($"ITEM {src.DisplayName} ({src.BaseType}): {orig.Count} lines written, {read.Item.Mods.Count} read back");
                if (orig.Count != read.Item.Mods.Count)
                {
                    Console.WriteLine("    WRITTEN:\n      " + sb.ToString().TrimEnd().Replace("\n", "\n      "));
                    Console.WriteLine("    READ BACK:\n      " + string.Join("\n      ", read.Item.Mods.Select(r => $"{r.Kind}: {r.Text}")));
                }
                foreach (var m in orig)
                {
                    var match = read.Item.Mods.FirstOrDefault(r => r.Text == m.Text || r.StatKey == m.StatKey);
                    if (match is null) { Console.WriteLine($"    MISSING  {m.Kind} {m.Text}"); missing++; }
                    else if (match.StatKey != m.StatKey) { Console.WriteLine($"    DIFFERS  {m.Kind} {m.Text}: listing {m.StatId}, read {match.StatId ?? "(none)"}"); differ++; }
                    else same++;
                }
            }
            Console.WriteLine($"ROUND TRIP: {same} lines read to the listing's own stat, {differ} to another stat, {missing} missing");
            break;
        }

    case "tiercheck":
        {
            // tiercheck <category> [n]: each live listing's affix tiers (the site's own numbers, ranges and item levels) against RePoE's table -
            // a check that the "Item level" button and the copied-line tiers number tiers as the trade site does.
            if (e.ModTiers is null) { Console.WriteLine("no RePoE mod table loaded"); break; }
            Console.WriteLine($"RePoE mods in the table: {e.ModTiers.Count}");
            var category = args.Length > 1 ? args[1] : "weapon.twomace";
            var n = args.Length > 2 ? int.Parse(args[2]) : 5;
            var q = new JsonObject
            {
                ["query"] = new JsonObject
                {
                    ["status"] = new JsonObject { ["option"] = "available" },
                    ["filters"] = new JsonObject { ["type_filters"] = new JsonObject { ["filters"] = new JsonObject { ["category"] = new JsonObject { ["option"] = category }, ["rarity"] = new JsonObject { ["option"] = "nonunique" } } } },
                },
                ["sort"] = new JsonObject { ["indexed"] = "desc" },
            };
            var search = await e.Trade.SearchAsync(e.Settings.League, q);
            int same = 0, other = 0, unknown = 0, levelSame = 0, levelOther = 0;
            foreach (var l in await e.Trade.FetchAsync(search, search.Ids.Take(n)))
            {
                var it = l.Item;
                var tags = e.Names.Tags(it.BaseType);
                if (tags is null) { Console.WriteLine($"no tags for base {it.BaseType}"); continue; }
                foreach (var m in it.Mods.Where(m => m.Kind is "explicit" or "fractured" && m.Tiers.Count == 1 && m.StatId != null))
                {
                    var t = m.Tiers[0];
                    if (t.Min is not { } mn || t.Max is not { } mx || t.Number <= 0) continue;
                    var tiers = e.ModTiers.TiersFor(tags, it.BaseType, m.StatKey);
                    var found = tiers?.FirstOrDefault(x => Math.Abs(x.Min - mn) < 0.01 && Math.Abs(x.Max - mx) < 0.01);
                    if (found is null) { unknown++; Console.WriteLine($"    NOT IN REPOE  {it.BaseType}: {t.Tier} {mn}-{mx} {m.Text}"); continue; }
                    if (found.Number == t.Number) same++;
                    else { other++; Console.WriteLine($"    OTHER NUMBER  {it.BaseType}: site {t.Tier} RePoE T{found.Number} of {tiers!.Count} ({found.Name}) {m.Text}"); }
                    if (t.Level is { } lv) { if (lv == found.Level) levelSame++; else { levelOther++; Console.WriteLine($"    OTHER LEVEL   {it.BaseType}: site @{lv} RePoE @{found.Level} {m.Text}"); } }
                }
            }
            Console.WriteLine($"TIER CHECK: {same} tiers numbered as the site does, {other} numbered otherwise, {unknown} ranges not in RePoE; item levels {levelSame} the same, {levelOther} different");
            break;
        }

    case "livetest":
    {
        // A search id, or a new search for online rare rings (one Search request).
        var id = args.Length > 1 ? args[1] : (await e.Trade.SearchAsync(e.Settings.League, JsonNode.Parse("""
            {"query":{"status":{"option":"online"},"filters":{"type_filters":{"filters":{"category":{"option":"accessory.ring"},"rarity":{"option":"rare"}}}}},"sort":{"price":"asc"}}
            """)!.AsObject())).Id;
        var url = new Uri($"wss://www.pathofexile.com/api/trade2/live/poe2/{Uri.EscapeDataString(e.Settings.League)}/{id}");
        Console.WriteLine($"search {id}; the site's answer to a made-up session:");
        using (var ws = new System.Net.WebSockets.ClientWebSocket())
        {
            ws.Options.CollectHttpResponseDetails = true;
            ws.Options.SetRequestHeader("Origin", "https://www.pathofexile.com");
            ws.Options.SetRequestHeader("User-Agent", PoE2PriceTool.Net.Http.UserAgent);
            ws.Options.SetRequestHeader("Cookie", "POESESSID=not-a-real-session");
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                await ws.ConnectAsync(url, cts.Token);
                var buffer = new byte[4096];
                var r = await ws.ReceiveAsync(buffer, cts.Token);
                Console.WriteLine($"  connected (HTTP {(int)ws.HttpStatusCode}); first frame: {r.MessageType} {System.Text.Encoding.UTF8.GetString(buffer, 0, r.Count)}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"  HTTP {(int)ws.HttpStatusCode}: {ex.Message}");
            }
            foreach (var h in new[] { "server", "cf-mitigated", "content-type" })
                if (ws.HttpResponseHeaders?.TryGetValue(h, out var v) == true) Console.WriteLine($"  {h}: {string.Join(", ", v)}");
        }
        Console.WriteLine("the app's live search on it for 15 s (nothing saved):");
        var live = new PoE2PriceTool.Live.LiveSearchService(e) { SaveChanges = false, Session = () => Task.FromResult<string?>("POESESSID=not-a-real-session") };
        live.Changed += run => Console.WriteLine($"  {DateTime.Now:HH:mm:ss} {run.Status}");
        if (live.Add(id, "test") is not { } test) { Console.WriteLine("  NOT TAKEN: the app did not read the search id"); return 1; }
        await Task.Delay(TimeSpan.FromSeconds(15));
        live.Stop(test);
        break;
    }

    case "monitor":
    {
        // The price monitor from the command line, for testing (Dillon 12-06 02:32: "I can help test this with you if you want to try and figure this out").
        // CLAUDE-CHOICE(cli-monitor): the saved monitor's name when the search is in monitors.json (so it writes the same data file as the app), else the
        // default name; its first run is compared with the last run recorded in that file, if any. Nothing in monitors.json changes.
        if (args.Length < 2) { Console.WriteLine("monitor <search id or link> [minutes] [runs]"); return 1; }
        var minutes = args.Length > 2 ? double.Parse(args[2], CultureInfo.InvariantCulture) : 30;
        var runs = args.Length > 3 ? int.Parse(args[3], CultureInfo.InvariantCulture) : 2;
        var monitors = new PoE2PriceTool.Monitoring.MonitorService(e) { SaveChanges = false };
        monitors.Load();
        if (monitors.ForCommandLine(args[1], out var why) is not { } mon) { Console.WriteLine("NOT TAKEN: " + why); return 1; }
        await monitors.LoadHistoryAsync(mon);
        Console.WriteLine($"monitor \"{mon.Spec.Name}\" ({mon.Spec.League}): {runs} runs, {minutes.ToString(CultureInfo.InvariantCulture)} min apart");
        Console.WriteLine($"data file: {PoE2PriceTool.Monitoring.MonitorService.FileFor(mon.Spec)}");
        if (mon.Latest is { } had) Console.WriteLine($"the first run is compared with the last recorded run, {had.Time.ToLocalTime():g} ({had.Listings.Count} listings)");
        for (var i = 1; i <= runs; i++)
        {
            if (i > 1)
            {
                Console.WriteLine($"  .. next run at {DateTime.Now.AddMinutes(minutes):HH:mm:ss}");
                await Task.Delay(TimeSpan.FromMinutes(minutes));
            }
            if (await monitors.RunOnceAsync(mon) is not { } rec)
            {
                Console.WriteLine(mon.RoomWait is { } room
                    ? $"RUN {i} NOT STARTED: waiting for room until {room.AtUtc.ToLocalTime():HH:mm:ss} - {PoE2PriceTool.Monitoring.MonitorService.RoomWhy(room)}"
                    : $"RUN {i} FAILED: {mon.LastError}");
                continue;
            }
            Console.WriteLine($"RUN {i} at {rec.Time.ToLocalTime():HH:mm:ss}: {PoE2PriceTool.Monitoring.MonitorService.CountsLine(rec, mon.LatestComparison)}");
            if (mon.LatestComparison is not { } c) continue;
            if (c.Count(PoE2PriceTool.Monitoring.MonitorComparison.Gone) > 0)
                Console.WriteLine($"  gone = {PoE2PriceTool.Monitoring.MonitorService.GoneMeaning(rec)}");
            foreach (var ch in c.Changes.Where(x => x.Back || x.Kind is not (PoE2PriceTool.Monitoring.MonitorComparison.Stayed or PoE2PriceTool.Monitoring.MonitorComparison.NotSeen
                         or PoE2PriceTool.Monitoring.MonitorComparison.TakenDown)))
                Console.WriteLine("  " + PoE2PriceTool.Monitoring.MonitorService.ChangeLine(ch, c, e.Format));
            // One line per seller who took down every listing (seller-left), not one per listing.
            foreach (var line in PoE2PriceTool.Monitoring.MonitorService.TakenDownLines(c, e.Format)) Console.WriteLine("  TAKEN DOWN " + line);
        }
        var sum = mon.Summary;
        // T78: sold = stayed away 6 h, gone (under 6 h) apart; the figures in the listings' own currency (MonitorSummary.Figures), never through today's rate.
        var fig = sum.Figures();
        static string Own(PoE2PriceTool.Monitoring.MonitorSummary.Left l) => l.Amount is { } a ? $"{PoE2PriceTool.Monitoring.MonitorService.Num(a)} {l.Currency}" : "no price";
        Console.WriteLine($"SINCE {sum.Since?.ToLocalTime():g}: {sum.Runs} runs, {sum.Sold} sold (stayed away 6 h), {sum.Waiting} gone under 6 h ({sum.FalseSales} more came back within 6 h and are not counted); " +
                          (fig is null ? "no sale prices yet" : $"their last prices median {PoE2PriceTool.Monitoring.MonitorService.Num(fig.Median)} {fig.Currency}, lowest {Own(fig.Lowest)}, highest {Own(fig.Highest)}") +
                          $"; {PoE2PriceTool.Monitoring.MonitorService.KeptIdText(sum.KeptId, sum.Matched)}");
        break;
    }

    case "uniques-check":
        return TrackedUniquesCheck.Run(e);
    case "flat-count-check":
        // Round 132: his "any one flat damage" pseudo line's count group on made-up gloves, a ring and a sword (FlatCountCheck) - built, never sent.
        return FlatCountCheck.Run(e);
    case "well-check":
        // Round 133: the desecration tiers over the Well of Souls (WellOfSoulsCheck): his three options matched offline; with a picture, the options read from it.
        return WellOfSoulsCheck.Run([.. args.Skip(1)], e);
    case "chaos-roll-check":
        // Round 136: the chaos roller's judging and loop on made-up copies and a made-up game (ChaosRollCheck) - nothing is clicked, pressed or searched.
        return ChaosRollCheck.Run(e);
    case "timeless-check":
        // Round 137: a timeless jewel searched by its seed, by any conqueror (TimelessCheck) - built, never sent.
        return TimelessCheck.Run(e);
    case "catalyse-check":
        // Round 138: the Omen of Catalysing Exaltation on made-up rings (CatalyseCheck) - the table, the catalysts and the odds; nothing is sent.
        return CatalyseCheck.Run(e);
    case "chaos-swap-check":
        // Round 146: a Chaos Orb's draw leaves out the modifier it took off, on made-up Massive Mitts (ChaosSwapCheck); nothing is sent.
        return ChaosSwapCheck.Run(e);
    case "filter-sounds":
        return FilterSoundsCommand.Run([.. args.Skip(1)]);
    case "filter-check":
        return FilterCheckCommand.Run([.. args.Skip(1)]);
    case "filter-prices":
        return await FilterPricesCommand.Run([.. args.Skip(1)], e);
    case "filter-uniques":
        return FilterUniquesCommand.Run([.. args.Skip(1)], e);
    case "filter-labels":
        return FilterLabelsCommand.Run([.. args.Skip(1)]);
    case "filter-superior":
        return FilterSuperiorCommand.Run([.. args.Skip(1)]);
    case "filter-compare":
        return await FilterCompareCommand.Run([.. args.Skip(1)], e);
    case "filter-every":
        return FilterEveryCommand.Run([.. args.Skip(1)]);
    case "filter-drop":
        return FilterDropCommand.Run([.. args.Skip(1)]);
    case "filter-exceptional":
        return FilterExceptionalCommand.Run([.. args.Skip(1)]);
    case "filter-parts":
        return FilterPartsCommand.Run([.. args.Skip(1)]);
    case "filter-shown":
        return FilterShownCommand.Run([.. args.Skip(1)]);
    case "filter-why":
        return FilterWhyCommand.Run([.. args.Skip(1)]);
    case "filter-audit":
        return FilterAuditCommand.Run([.. args.Skip(1)]);
    case "update-check":
    {
        // Round 92: where a git copy stands against GitHub, as the Update button sees it. update-check <copy folder> [--fetch]
        if (args.Length < 2) { Console.Error.WriteLine("usage: update-check <copy folder> [--fetch]"); return 2; }
        var st = PoE2PriceTool.Updates.GitUpdates.Check(args[1], fetch: args.Contains("--fetch"));
        Console.WriteLine($"kind {st.Kind}, behind {st.Behind}, ahead {st.Ahead}, head {st.Head}, changed {st.Changed.Count}: {st.Words}");
        foreach (var line in st.Incoming) Console.WriteLine("  new: " + line);
        return 0;
    }
    case "waystone-regex-check":
        return WaystoneRegexCheck.Run();
    case "waystones-check":
        return WaystoneCheck.Run(e, [.. args.Skip(1)]);
    case "pages-check":
        return WaystoneCheck.RunPages(e, [.. args.Skip(1)]);
    case "tablets-price":
        return await WaystoneCheck.PriceTablets(e, args[1]);
    case "waystones-look":
        // waystones-look <searches.json> --send: real trade searches of Waystones by exact numbers (WaystoneLookCommand).
        return await WaystoneLookCommand.Run([.. args.Skip(1)], e);
    case "tablets-look":
        // tablets-look <searches.json> --send: real trade searches of tablets (TabletLookCommand).
        return await TabletLookCommand.Run([.. args.Skip(1)], e);
    case "waystones-price":
        return await WaystoneCheck.Price(e, args[1]);
    case "waystones-trace":
        // waystones-trace [file]: his tracer counted (round 76, WaystoneTraceCommand.cs); reads only.
        return WaystoneCheck.Trace(args.Length > 1 ? args[1] : null);
    case "craft-odds":
        return CraftOddsCommand.Run([.. args.Skip(1)], e);
    case "tier-check":
        if (TierCheckCommand.Run(args.Skip(1).ToArray(), e) != 0) return 1;
        break;

    case "query":
        // query <file> [ev=500 ...]: the trade query the price check would send for the copied item, with its "At least" boxes - built, never sent.
        if (QueryCommand.Run(args.Skip(1).ToArray(), e) != 0) return 1;
        break;

    case "pob-import":
        // pob-import <file | link> [--code <out>] [--all]: a Path of Building build read as the Skill tree page's importer reads it (round 59).
        if (PobImportCommand.Run(args.Skip(1).ToArray()) != 0) return 1;
        break;

    case "fetch-check":
        {
            // fetch-check <fetch.json> (round 96): a saved trade fetch answer read offline as the app reads it - each listing's item and its lines (kind,
            // stat id, the stat's own words, the number, the cultivated mark) - no seller, no request. Shows whether every line's words sit on their own id.
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(args[1]));
            var results = doc.RootElement.TryGetProperty("result", out var rs) ? rs : doc.RootElement;
            var n = 0;
            foreach (var r in results.EnumerateArray())
            {
                if (PoE2PriceTool.Net.Listing.Parse(r) is not { } l) continue;
                Console.WriteLine($"FETCH #{++n} {l.Item.DisplayName} | {(l.Price is { } p ? $"{p.Amount.ToString(CultureInfo.InvariantCulture)} {p.Currency}" : "no price")}");
                foreach (var m in l.Item.Mods)
                    Console.WriteLine($"   {m.Kind,-9} {m.StatKey,-18} {(m.Value?.ToString("0.##", CultureInfo.InvariantCulture) ?? "-"),6} {(m.Cultivated ? "CULTIVATED " : "")}{m.Text}   <id's words: {e.Stats.TextForKey(m.StatKey) ?? "?"}>");
            }
            Console.WriteLine($"FETCH CHECK: {n} listings read");
            break;
        }

    case "raw-query":
        {
            // raw-query <file.json> --send (round 57): the one real trade search of a query written by hand, to see what the site does with a filter. Prints how
            // many are listed and, of the first 10, each one's base, that base's attributes and its three defences - no seller.
            var raw = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(args[1]))!.AsObject();
            if (!args.Contains("--send")) { Console.WriteLine("not sent (add --send)\n" + raw.ToJsonString()); break; }
            var found = await e.Trade.SearchAsync(e.Settings.League, raw);
            var first = found.Ids.Count == 0 ? [] : await e.Trade.FetchAsync(found, found.Ids.Take(10));
            Console.WriteLine($"RAW listed {found.Total}");
            foreach (var l in first)
                Console.WriteLine($"RAW-LISTING {l.Item.BaseType} | {PoE2PriceTool.Data.BaseChoice.AttributeWords(PoE2PriceTool.Data.BaseChoice.AttributesOf(l.Item.BaseType))} | ilvl {l.Item.ItemLevel} | ar {l.Item.Armour:0.#} ev {l.Item.Evasion:0.#} es {l.Item.EnergyShield:0.#}");
            break;
        }

    case "guard":
        break;

    default:
        Console.WriteLine($"unknown command \"{cmd}\"");
        return 1;
}

foreach (var p in e.Guard.Status())
    Console.WriteLine($"guard {p.Policy}: {string.Join(", ", p.Rules.Select(r => $"{r.Used}/{r.Allowed} per {r.PeriodSec}s"))}{(p.LockedUntilUtc is { } lu ? $"  LOCKED until {lu.ToLocalTime():T}" : "")}");
return 0;
