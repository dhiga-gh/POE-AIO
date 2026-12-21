# POE AIO

**An all-in-one companion app for Path of Exile 2 on Windows.** Copy an item in the game and it is priced against live trade listings.
Your Waystones, tablets and stash tabs are read and priced, and the valuable ones are ringed over the game. A crafting planner, a loot
filter editor, the Conquerors of Wraeclast castle map, a campaign guide, the trade site, a price monitor and a compendium of the game's own
data sit in the same window - and you can ask it things out loud while you play.

![The price check: a copied unique priced against its listings, with Currency Exchange prices across the top](docs/readme/price-check.png)

## What it does

- [Price check](#price-check---ctrlc-an-item-in-the-game) - [Waystones, tablets and your stash](#waystones-tablets-and-your-stash) -
  [Crafting bases](#crafting-bases---plan-a-craft-and-what-it-costs) - [Prices across the top](#prices-across-the-top) -
  [Loot filter](#loot-filter) - [Castle war](#castle-war---conquerors-of-wraeclast) - [Campaign](#campaign-mode) -
  [Compendium](#compendium---read-from-the-games-own-files) - [Item search and the price monitor](#item-search-live-searches-and-the-price-monitor) -
  [Overlays](#overlays-over-the-game) - [The assistant](#ask-it-while-you-play---the-assistant) - [Coming next](#coming-next) - [Credits](#credits-and-thanks)

### Price check - Ctrl+C an item in the game
- The app reads the copied item (Ctrl+Alt+C adds each modifier's tier), searches the trade site for items like it and prices it.
- Every listing is graded against yours - **Worse**, **About as good** or **Better than yours** - by the modifiers' tiers, not only their
  numbers, and the page flags it when the cheapest listing is already better than your item.
- Two prices side by side: an **Undercut** price (under the cheapest better one) and an **Accurate** price (the median of the ones as good as yours).
- Change the item before searching again: tick or untick lines, set a line exact or at least, edit a value or a tier, remove a modifier and add
  another, add sockets and runes, see armour and DPS at 20% quality, add the trade site's pseudo totals, and price uniques' cultivated modifiers.
- **New item**: price something you don't own yet - pick a base (or "Any Two Hand Sword" to search every base of a class) or a unique, set the
  rarity and item level, and fill its empty slots.

<table>
  <tr>
    <td width="50%"><img src="docs/readme/edit-lines.png" alt="Editing a copied dagger's modifiers: tiers, exact values, edit and remove buttons"></td>
    <td width="50%"><img src="docs/readme/new-item.png" alt="New item: every Two Hand Sword base with its damage, and an Any Two Hand Sword tile"></td>
  </tr>
  <tr>
    <td>Each line of a copied item: its tier, Exact, edit and remove.</td>
    <td>New item: bases with their damage, or any base of a class.</td>
  </tr>
</table>

### Waystones, tablets and your stash
- **Read the page open in game**: open your Waystones, your tablets, a tab of your shop or an ordinary stash tab and press the button - in the
  app, or on the small bar over the game. The app moves the pointer over each slot and copies it with Ctrl+C (no clicks, no other keys),
  then prices every item on the page.
- **Waystones are priced on their own**: a table of live listings by tier and by Monster Rarity, Monster Effectiveness, Item Rarity and Pack
  Size is kept fresh in the background, a part at a time, so a page is priced the moment it is read.
- **Tablets too**: each kind (Breach, Delirium, Ritual, Abyss, Overseer, Temple, Expedition, Irradiated) is priced by the lines that matter
  on it, against listings with all their uses left.
- **Buy maps**: find Waystones by how many of their modifiers feed each pool - two Effectiveness rolls, one Item Rarity roll - with a least
  total per pool, and sort the cheapest listings by any pool; find tablets by picking the kind and ticking its lines (the common ones first,
  the rest folded below, prefixes and suffixes apart), each with a least roll. Open the same search on the trade site to buy.
- **Ringed in the game**: the priced items are ringed over the game's own stash page; pick a price bracket and only those light up.
- **Your shop**: a tab of your merchant is read the same way and every asking price is held against the market - the ones that are off are
  listed and marked in the game.
- **Public stash tabs**: load your public tabs, price every item and see each tab as the game lays it out, notable items marked.
- **Net worth**: Ctrl+C your currency stacks in the game and the card adds them up at Currency Exchange prices.

<table>
  <tr>
    <td width="50%"><img src="docs/readme/stash-waystones.png" alt="A page of Waystones read from the game and priced, with the Waystone price table and price brackets"></td>
    <td width="50%"><img src="docs/readme/stash-tabs.png" alt="Stash tabs: a currency tab priced slot by slot, price brackets and the net worth card"></td>
  </tr>
  <tr>
    <td>A Waystone page read from the game: each Waystone priced, the price table and the brackets.</td>
    <td>A public currency tab priced slot by slot, and the net worth card.</td>
  </tr>
</table>

![Buy maps: tier 15 Waystones with two or more Monster Effectiveness rolls, sorted by their Item Rarity rolls](docs/readme/buy-maps.png)

### Crafting bases - plan a craft and what it costs
- Build a base to craft on: item class and attributes, any base of the class or one base, rarity, item level, sockets and the modifiers it
  must start with (up to a tier). Its price comes from the trade site.
- Set its outcomes - the best, middle and worst case - and the currency that makes each line: an orb, an essence, an omen.
- The odds of each case are worked out from the game's own modifier pool and poe2db's weights ("0.53% · 1 in 189"), with what one try
  costs, what it costs until it hits, and what the finished item sells for - so you can see whether a craft pays before you start it.

![Crafting bases: a list of bases with their prices, and the outcomes of a boots craft with their odds and costs](docs/readme/crafting-bases.png)

### Prices across the top
- Currency Exchange prices for the currencies you pick (several sets, arrows to switch), each tile with its ratios, volume and recent change,
  and which currency is cheapest to pay for it with. Show a price, the price per orb, or the ratio.
- **Prices in**: one click switches every price in the app between exalted, divine and chaos orbs.
- **Price history**: the chart button on a tile draws its price by the hour, day or week, from GGG's hourly exchange history.
- **Headhunter and Mageblood**: their prices (not corrupted) are tracked every hour beside the currencies, with the same charts.
- An **Update** button that takes the newest version from GitHub when one is out.

<img src="docs/readme/price-history.png" width="440" alt="Price history of the Divine Orb by the hour, with a point's price on hover">

### Loot filter
- Opens the filter you use (NeverSink's, from FilterBlade or the game's folder) as brackets - Jackpot, Great, Good, Fine and down - with each
  bracket's look and sound; drag an item to another bracket, split a base by item level, rarity or tier, and the change list says what moved.
- Bases and uniques can be priced right on the page, and **Save to the game** writes the filter where the game reads it.
- Type what you want to see or hide ("two-handed swords from level 72, rares only tier 5"), or press F9 and say it.
- FilterBlade's own site is inside the app too, on the Compendium.

![Loot filter: the currency brackets of a NeverSink filter, with the change list](docs/readme/loot-filter.png)

### Castle war - Conquerors of Wraeclast
- The war's map from GGG's own public castle list, read again every 5 minutes while it shows: every castle with its faction, commanders,
  strength and the castles linked to it, named where the name is known.
- Mark your castle and the one you are heading for: the way there along the map's links, and the nearest castles of the other factions.
- **Arrows over the Atlas**: a small bar over the game points you to the castle you are heading for as you move around the Atlas.

![Castle war: the castle map around your castle, the way to the castle you picked and its details](docs/readme/castle-war.png)

### Campaign mode
- Switch on Campaign mode and the app follows the game's log: the zone you are in, its monster level and your character's level.
- Press F3 in the game for a panel over it with the zone's layouts and layout clues, from Mobalytics' campaign layout guides, and the next zone.
- The Compendium's **Campaign** tab has the same guide act by act, and the **Skill tree** counts the passive and weapon set points your
  quests gave the character you are playing, read from the game's log.

### Compendium - read from the game's own files
- **Modifiers** by item class and base, with tiers, item level ranges, tags and spawn weights; **Uniques** with their lines; **Skills** and
  **Keywords**. It is read again when the game updates, so it is always the current patch.
- **New in 1.0**: sections at the top that hold what 0.5 did not have - uniques, gems, modifier families and keywords - and marks on what changed.
- **Regex**: stash search strings you keep and copy with a click, and a **Waystone regex builder** (at least this much Monster Rarity, Item
  Rarity, Pack Size and so on, within the game's 250 characters).
- **Skill tree** with Path of Building build import, the **Castle war** map, the **Campaign** guide and FilterBlade.

<table>
  <tr>
    <td width="50%"><img src="docs/readme/compendium-uniques.png" alt="Compendium uniques: Headhunter's lines and keywords"></td>
    <td width="50%"><img src="docs/readme/compendium-modifiers.png" alt="Compendium modifiers: every dagger base and the modifier groups it can roll"></td>
  </tr>
</table>

### Item search, live searches and the price monitor
- The trade site inside the app, signed in once. Every search is kept in a **search history** - the two newest days open, older days folded under one head.
- Make a search live and it keeps watching for new listings; several live searches run at once.
- **Price monitor**: runs a search again on a timer and notes which listings left, stayed or dropped their price - what items really sell for.

<img src="docs/readme/search-history.png" width="360" alt="Item search: the search history by day, older days folded">

### Overlays over the game
They draw over the game (windowed or borderless):
- **Stash rings** on a Waystone, tablet, shop or stash page, with the read button's bar.
- **Alt overlay**: hold Alt over an item in the game and a panel beside the pointer shows how good each modifier's roll and tier is for the
  item's level.
- **Castle arrows** over the Atlas, the **campaign panel** (F3) and the **assistant's panel** (F9).

### Ask it while you play - the assistant
- Hold **F9** in the game and say what you want - "what's a divine worth", "hide two-handed swords below tier 5". The speech becomes text on
  your PC (Whisper; the recording stays in memory), and Claude Code answers through the app's own tools, which the app serves to it as an
  **MCP server**: prices, your recent price checks, the price monitors, the Compendium, where you are in the campaign, the app's settings and
  the loot filter.
- The answer shows in a small panel over the game and fades away. Questions can be typed in the app too.
- Needs Claude Code installed and signed in; it runs on your own Claude plan.

## Getting it

Needs Windows 10 or 11 (64-bit), the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), the Microsoft Edge WebView2 Runtime
(part of Windows 11) and Path of Exile 2 installed through Steam or Epic (the app reads the game's own files).

    git clone --recurse-submodules https://github.com/dhiga-gh/POE-AIO.git
    cd POE-AIO
    dotnet build src\App\PoE2PriceTool.App.csproj -c Release

The app is then `src\App\bin\Release\net10.0-windows\PoE2PriceTool.App.exe`. The full steps, with shortcuts and the first start, are in
[`tools/friend/FRIEND_SETUP.md`](tools/friend/FRIEND_SETUP.md); taking updates with the **Update** button is in
[`tools/friend/GIT_UPDATES.md`](tools/friend/GIT_UPDATES.md).

Optional: [Path of Building 2](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2) for the uniques' lines (if it is not installed
the app fetches the same files from its GitHub), and Claude Code for the assistant.

Your settings, searches, sign-in and caches stay on your PC: this repository holds only the program, and `.gitignore` keeps everything else out.

## Credits and thanks

POE AIO stands on the work of these people and projects:

- **NeverSink** - the loot filter the Loot filter page is built on ([NeverSink's filter for PoE2](https://github.com/NeverSinkDev/NeverSink-Filter-for-PoE2),
  MIT), and **[FilterBlade](https://www.filterblade.xyz)** - its item lists and alert sounds (MIT, NeverSink), and the site itself on the Compendium.
- **[Path of Building Community](https://github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2)** - the Skill tree's path rules and drawing are
  ported from Path of Building's own code (MIT, (c) 2016 David Gowor), builds are imported from its codes and files, and the uniques' lines
  come from its data.
- **[poe2db.tw](https://poe2db.tw)** - the modifier weights in the Compendium and the crafting odds (estimates from Krakenbul's recombinator
  work, CC BY-NC-SA 3.0, credited wherever they show).
- **[RePoE](https://repoe-fork.github.io/poe2/)** - lists of the game's base items and modifiers.
- **[dat-schema](https://github.com/poe-tool-dev/dat-schema)** (poe-tool-dev, MIT) - how the game's data tables are laid out, so the app reads
  them straight from the game.
- **[LibGGPK3](https://github.com/aianlinb/LibGGPK3)** (aianlinb, AGPL-3.0) - reads the game's packed files and pictures.
- **[poe2.re](https://github.com/veiset/poe2.re)** (veiset) - the Waystone regex's search anchors and number patterns.
- **[Mobalytics](https://mobalytics.gg/poe-2)** - the campaign layout guides, read in the app when campaign mode asks for them.
- **Whisper** (OpenAI's speech model, run by whisper.cpp through Whisper.net) and **NAudio** - speech to text on your PC.
- **Claude Code** (Anthropic) and the **Model Context Protocol** C# SDK - the assistant.
- **Grinding Gear Games** - the game, and the public trade site, Currency Exchange history, passive tree export and castle list the app reads.

## Fair use of the trade site

Prices come from GGG's public Currency Exchange history and the official trade site. Every trade request goes through one request guard that
stays under the limits the site reports (a lockout would show in the log as `GUARD BREACH`), and background pricing waits its turn behind
what you ask for.

## Not affiliated with Grinding Gear Games

POE AIO is a fan-made tool. It is not affiliated with or endorsed by Grinding Gear Games; Path of Exile is a trademark of Grinding Gear Games.
It reads the game's files on your PC, the game's log, the items you copy, the stash tabs you show it, and pictures of the game's
window to find a stash page or the Atlas under its overlays.

Licence: AGPL-3.0 (`LICENSE`), as the bundled game-file library LibGGPK3 is. The other libraries and data and their licences:
`external/README.md`.

---

## For developers

The app is C# / .NET 10 / WPF: `src/Core` (the engine: pricing, the trade site, the game's files), `src/App` (the window) and `src/Cli`
(the same engine on the command line). The design notes and the features table (`ITEMS.md`) stay on the author's PC.

### Run

    dotnet run --project src/App

The command line runs the same engine without the window:

    dotnet run --project src/Cli -- header          # the header's prices
    dotnet run --project src/Cli -- tabs Name#1234  # read and price your public tabs
    dotnet run --project src/Cli -- bases           # price crafting-bases.json
    dotnet run --project src/Cli -- stats life      # stat texts for the JSON files
    dotnet run --project src/Cli -- sample accessory.ring 5

The window can draw itself off-screen into a picture and close, for checking it without showing it:

    dotnet run --project src/App -- --snapshot window.png --sample   # with a pretend tab of live listings
    dotnet run --project src/App -- --snapshot bases.png --page 2    # a page first: 0 price check, 1 stash tabs, 2 crafting bases, 3 item search, 4 price monitor, 5 compendium, 6 settings, 7 loot filter
    dotnet run --project src/App -- --snapshot check.png --copy item.txt   # the price check with a copied item's text read from a file

From the command line, `copy <file>` reads a file as a copied item; `roundtrip <category> [n]` writes live listings out as copied text and
reads them back, to check the reader.

### Where things are

- `config/` - the files you edit: `settings.json`, `header.json`, `notable-affixes.json`, `crafting-bases.json` (comments allowed).
- `data/` (beside `config/`, kept out of git) - caches, `guard.json` (the request log that keeps the app under the trade site's limits across
  restarts), `tiers.json` (tier ranges learned from listings), `history.jsonl` (every refresh's prices), `log.txt` (everything the app reports),
  `errors.jsonl` (every error with what led to it) and `checks.jsonl` (each price check: its lines, why each was used or left out, its searches
  and their links). Every copy of the app uses this one folder (run from outside the repo: `%LOCALAPPDATA%\PoE2PriceTool\`).
- `%LOCALAPPDATA%\PoE2PriceTool\webview2\` - the in-app browser, with your trade site sign-in.
- One copy runs at a time: starting the app again brings the running window to the front. The check runs (`--snapshot`, `--shot`,
  `--offscreen`) may run beside it; they never read the clipboard or start saved live searches.

### Fuel

- Header and every currency price: GGG's Currency Exchange history (official, public, hourly).
- Your public tabs, unique prices, notable-affix prices and crafting bases: the PoE2 trade site's search, through one request guard
  that stays one request under every limit the site reports. A lockout is logged as `GUARD BREACH` and should never appear.
- Item names for the exchange's internal ids: RePoE's PoE2 export (repoe-fork.github.io/poe2).
