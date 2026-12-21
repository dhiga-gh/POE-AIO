# POE AIO

**An all-in-one companion app for Path of Exile 2 on Windows.** Copy an item in the game and it is priced against live trade listings; your
stash tabs are priced and lit up in the game; your loot filter, the trade site, a price monitor and a compendium of the game's own data sit in
the same window beside the game.

![The price check: a copied unique priced against its listings, with Currency Exchange prices across the top](docs/readme/price-check.png)

## What it does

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

### Stash tabs and net worth
- Reads your public stash tabs, prices every item and draws each tab as the game lays it out, notable items marked.
- **Price brackets** (100+, 50-100, 20-50 chaos ...): pick one and the matching items are ringed over the game's own stash tab.
- Waystones and precursor tablets are priced from a table of live listings; "Read the page open in game" prices the tab on your screen.
- **Net worth**: Ctrl+C your currency stacks in the game and the card adds them up at Currency Exchange prices.

![Stash tabs: a currency tab priced slot by slot, price brackets and the net worth card](docs/readme/stash-tabs.png)

### Loot filter
- Opens the filter you use (NeverSink's, from FilterBlade or the game's folder) as brackets - Jackpot, Great, Good, Fine and down - with each
  bracket's look and sound; drag an item to another bracket, split a base by item level, rarity or tier, and the change list says what moved.
- Bases and uniques can be priced right on the page, and **Save to the game** writes the filter where the game reads it.
- Type what you want to see or hide ("two-handed swords from level 72, rares only tier 5"), or press F9 and say it (needs Claude Code, below).

![Loot filter: the currency brackets of a NeverSink filter, with the change list](docs/readme/loot-filter.png)

### Compendium - read from the game's own files
- **Modifiers** by item class and base, with tiers, item level ranges, tags and spawn weights; **Uniques** with their lines; **Skills**,
  **Keywords** and the **Campaign**.
- A **Regex** tab for stash search strings (with a Waystone regex builder), the **Castle war** map for Conquerors of Wraeclast, the **Skill tree**
  with Path of Building build import, and FilterBlade inside the app.
- It is read again when the game updates, so it is always the current patch.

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
- **Crafting bases**: keep a list of bases you craft on, with their prices and the currency, odds and cost of each outcome.

<img src="docs/readme/search-history.png" width="360" alt="Item search: the search history by day, older days folded">

### Across the top
- Currency Exchange prices for the currencies you pick (several sets, arrows to switch), with their ratios, volume, recent change and price
  history charts. Headhunter and Mageblood prices sit beside them.
- An **Update** button that takes the newest version from GitHub when one is out.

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
the app fetches the same files from its GitHub), and Claude Code for the in-app assistant (F9: typed or spoken questions, loot filter changes).

Your settings, searches, sign-in and caches stay on your PC: this repository holds only the program, and `.gitignore` keeps everything else out.

## Fair use of the trade site

Prices come from GGG's public Currency Exchange history and the official trade site. Every trade request goes through one request guard that
stays under the limits the site reports (a lockout would show in the log as `GUARD BREACH`), and background pricing waits its turn behind
what you ask for.

## Not affiliated with Grinding Gear Games

POE AIO is a fan-made tool. It is not affiliated with or endorsed by Grinding Gear Games; Path of Exile is a trademark of Grinding Gear Games.
It reads the game's files on your PC, the items you copy and the stash tabs you show it.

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
