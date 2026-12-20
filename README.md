# PoE2 Price Tool

A small window that sits beside Path of Exile 2: a header with Currency Exchange prices, your public stash tabs priced and drawn as
the game lays them out (notable items in gold), and a crafting-base tracker. Dillon's words, decisions and the features table are in
`ITEMS.md`, which stays on his PC: this repository holds only the program (see `.gitignore`).

Setting it up on another PC: `tools/friend/FRIEND_SETUP.md`. Taking the updates: `tools/friend/GIT_UPDATES.md` - in a git copy the app's **Update**
button (title bar, beside the prices' Refresh) takes them: it closes the app, pulls from GitHub, builds and opens it again (`tools/friend/pull-update.ps1`).

Licence: AGPL-3.0 (`LICENSE`), as the bundled game-file library LibGGPK3 is.

## Run

    dotnet run --project src/App

The command line runs the same engine without the window:

    dotnet run --project src/Cli -- header          # the header's prices
    dotnet run --project src/Cli -- tabs Name#1234  # read and price your public tabs
    dotnet run --project src/Cli -- bases           # price crafting-bases.json
    dotnet run --project src/Cli -- stats life      # stat texts for the JSON files
    dotnet run --project src/Cli -- sample accessory.ring 5

The window can draw itself off-screen into a picture and close, for checking it without showing it:

    dotnet run --project src/App -- --snapshot window.png --sample   # with a pretend tab of live listings
    dotnet run --project src/App -- --snapshot bases.png --page 2    # a page first: 0 price check, 1 stash tabs, 2 crafting bases (refreshed), 3 live search, 4 price monitor, 5 settings
    dotnet run --project src/App -- --snapshot check.png --copy item.txt   # the price check with a copied item's text read from a file

The price check: copy an item in the game (Ctrl+C, or Ctrl+Alt+C for each mod's tier) and the app prices it and adds it to its running list.
Copied text that is not an item is ignored. From the command line: `copy <file>` reads a file as a copied item; `roundtrip <category> [n]`
writes live listings out as copied text and reads them back, to check the reader.

## Where things are

- `config/` - the files you edit: `settings.json`, `header.json`, `notable-affixes.json`, `crafting-bases.json` (comments allowed).
- `data/` (beside `config/`, kept out of git) - caches, `guard.json` (the request log that keeps the app under the trade site's limits across
  restarts), `tiers.json` (tier ranges learned from listings), `history.jsonl` (every refresh's prices), `log.txt` (everything the app reports),
  `errors.jsonl` (every error with what led to it) and `checks.jsonl` (each price check: its lines, why each was used or left out, its searches
  and their links). Every copy of the app uses this one folder (run from outside the repo: `%LOCALAPPDATA%\PoE2PriceTool\`).
- `%LOCALAPPDATA%\PoE2PriceTool\webview2\` - the Live search page's browser, with your trade site sign-in.
- One copy runs at a time: starting the app again brings the running window to the front. The check runs (`--snapshot`, `--shot`,
  `--offscreen`) may run beside it; they never read the clipboard or start saved live searches.

## Fuel

- Header and every currency price: GGG's Currency Exchange history (official, public, hourly).
- Your public tabs, unique prices, notable-affix prices and crafting bases: the PoE2 trade site's search, through one request guard
  that stays one request under every limit the site reports. A lockout is logged as `GUARD BREACH` and should never appear.
- Item names for the exchange's internal ids: RePoE's PoE2 export (repoe-fork.github.io/poe2).
