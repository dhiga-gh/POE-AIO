# POE AIO - applying a patch (instructions for Claude)

This zip updates an existing POE AIO folder (set up from `FRIEND_SETUP.md`). It holds only the program files that changed; your user's
`config\` settings and `data\` folder are never in it and stay as they are.

1. **Close POE AIO** (its window, and its icon in the tray if there is one). Check no `PoE2PriceTool.App.exe` is still running.
2. **Find the app's folder** - the one holding `src`, `external`, `config` and `PoE2PriceTool.slnx` (the desktop shortcut points into it).
3. **Copy this zip's `POE-AIO` folder over it**, replacing files that already exist.
4. **Delete the files listed under `removed`** in this zip's `MANIFEST.json`, if any (paths relative to the app's folder).
5. **Build again** from the app's folder: `dotnet build src\App\PoE2PriceTool.App.csproj -c Release` - it should end with "Build succeeded".
6. **Start POE AIO** from the shortcut.
7. **Keep** this zip's `MANIFEST.json` beside the old one: the next patch is made against it.

## What this patch adds

See the notes below (written for each patch).

### Patch of 2026-12-11 (made against POE-AIO-2026-12-10) - the Skill tree for the 1.0 tree

Five files, all in `src\App\SkillTree` (the page is plain HTML and JavaScript; the build copies it next to the program):
- **The lines between the nodes are back on the 1.0 tree.** GGG's 1.0 tree file no longer has the list of links the page drew; the page now
  builds them from each node's own links (straight lines and arcs). Before this patch the 1.0 tree showed its nodes with no lines.
- **1.0's ascendancy choices can be picked.** 15 ascendancy nodes in 1.0 offer versions (the Master at Arms' Lessons in War, Formative Years and
  Defensive Styles, Pathfinder's Path Seeker, the Infernalist's Infernal Covenant, ...). Taking one opens a pop-up with each version's icon, lines
  and granted skill; a right-click on a taken one opens it again to change the pick. The picked version's icon and lines show on the node, in its
  hover box and in the Summary, and the pick is kept with the build (and undone with Ctrl+Z).
- Not in GGG's data, so not shown: what the Master at Arms' Warband passives become after a warband is picked.
- After the build, the Skill tree shows the new version the next time it is opened (Compendium > Skill tree).

### Patch of 2026-12-11e (made against POE-AIO-patch-2026-12-11d) - Path of Exile 2 1.0

**Before the first start after this patch - keep the 0.5 data (for the Compendium's "New in 1.0" lists):** open `data\game\manifest.json` and
read `gameIndexWriteUtc`. If it is before 2026-12-11, the folder still holds 0.5's data: copy the whole `data\game` folder to
`data\backups\game_0.5_before_1.0` (create `data\backups` if needed) before starting POE AIO. If it is 2026-12-11 or later, skip this: the
app has already read the 1.0 files, and the "New in 1.0" lists simply do not show. Nothing else in `data` is touched.

On its first start the app rebuilds its game data from the 1.0 files by itself (about 10 seconds, in the background).

- **The 1.0 game files are read.** A new `external\dat-schema\schema.min.json` (1.0's tables); a column 1.0 renamed is found under its new
  name; 1.0's modifier kinds are numbered as 1.0 numbers them. Before this patch the app could not build its modifiers from the 1.0 files.
- **1.0's three shield classes** (Tower Shields, Targes, Crest Shields, which replaced 0.5's one "Shield" class) work in the price check,
  the Compendium and crafting; the trade site still searches them as one Shield category.
- **Two shared lists in `config`** (`notable-affixes.json`, `mod-categories.json`) carry 1.0's renamed trade-site texts (the Bow/Quiver
  "Surpassing chance to fire an additional Projectile" line).
- **Compendium:**
  - "New in 1.0" sections (in the app since the last patch; they show once it reads 1.0): the gems, uniques and modifier families 0.5
    did not have (needs the 0.5 copy above).
  - "New unique modifiers": the unique modifiers new in 1.0.
  - "Bloodforged Modifiers (Bloodmark)" on every gear class, with a chip per Bloodvial.
  - A **Keywords** tab: the game's own keyword pop-ups (Blood-Soaked, Bleeding, Armour, ...) with their definitions, searchable.
  - The keywords a modifier or unique uses are shown with their definitions in its side window.
- **Expand buttons:** a button below "Edit prices" makes the open page fill the window; Item search has one beside "Copy URL" that makes the
  trade site fill the window, and the left pane's own expand moved to the top. Esc or the same button brings everything back.
- Still waiting on others' updates (they come with a later data read, no patch needed): RePoE's 1.0 files (New item and Crafting still list
  0.5's bases) and Path of Building 2's 1.0 uniques (about 85 new uniques show without their lines).

### Patch of 2026-12-11f (made against POE-AIO-patch-2026-12-11e) - New item from the 1.0 game files, Compendium marks, keyword links

Apply it as the others: copy the zip's POE-AIO folder over the app folder, delete anything its MANIFEST.json lists under "removed", rebuild.
No data step: on its first start the app rebuilds its game data by itself (it now also writes `data\game\keywords.json`).

- **New item reads the 1.0 game files' bases**, not RePoE's 0.5 list: every 1.0 base shows (Daggers up to Crescent Dagger, level 79;
  One Hand Swords up to Molten Shortsword, 79; Two Hand Swords up to Primordial Blade, 90), and picking a base shows its implicit
  modifiers on the right.
- **Compendium marks:** a NEW mark on what 1.0 added and a CHANGED mark on what 1.0 changed (gems, uniques, modifiers, keywords), with tick
  boxes to show only the new or only the changed ones. They compare against `data\backups\game_0.5_before_1.0` (the 11e step); without
  that folder no marks show.
- **Keyword links:** a keyword named inside another keyword's text (Blood Stance inside Blood-Soaked) is underlined; clicking it opens it.
- Fixes: the Compendium's search box keeps its full width; a list with nothing picked no longer shows an empty card on the right.

### Patch of 2026-12-11g (made against POE-AIO-patch-2026-12-11f) - the dagger skills in one group

Apply it as the others. One file: in Compendium > Skills, the dagger skills not cut from a gem (Dagger Stab, Parry, Batwing Brume) now sit in
the game's own "Dagger & Trap" group with the other dagger skills (29), instead of a separate "Dagger" entry of 4 that looked like the whole list.

### Patch of 2026-12-11h (made against POE-AIO-patch-2026-12-11g) - the Compendium Regex tab

Apply it as the others. No data step.

- **Compendium > Regex** (after Keywords): your own saved regexes, each a card with a title, the regex and notes; a click on a card copies the
  regex. "+ New regex" and the pencil on a card open an editor on the right (Title, Regex, Notes; Save, Cancel, Delete). The search box filters
  them. They are saved in `config\regexes.json`, created on the first save (the previous version kept as `regexes.json.bak`).

### Patch of 2026-12-11i (made against POE-AIO-patch-2026-12-11h) - skill levels to 40, commas in numbers, the agent's Compendium tabs

Apply it as the others. No data step: on its first start the app builds the Compendium's game data again from the game's files by itself (the
log says "Game data (Compendium): built from the game's files in ... s"; about 10 s here, up to a minute or two on a slower disk).

- **Compendium > Skills:** a gem's level pills go to 40 where the game has the levels (levels 21-40 are the ones reached with "+ levels" from
  gear, passives or corruption; they show character level 90, as Path of Building 2 does). Supports keep 1 level.
- **Commas:** numbers of 4 digits or more on the modifier, unique and skill-level lines read "1,010.7". The search still finds "1010".
- **The agent / MCP:** open_compendium also opens Keywords (a keyword by name, its definition said back), Regex (a regex picked by its title is
  copied, as a click on its card does), Skill tree and FilterBlade (their tab shown).

### Patch of 2026-12-13 (made against POE-AIO-patch-2026-12-11i) - price check by rarity, DPS, defences and item level; New item's weapon numbers

Apply it as the others, with one extra check before step 3:

**`config\notable-affixes.json` - keep the user's own edits.** This patch changes that shared list. Before copying, compare the user's file with the
version of the last patches: its SHA-256 should be the one written for `config/notable-affixes.json` in the newest kept MANIFEST.json that lists it
(2026-12-11e's). If it is the same, copy the new one over it. If it differs, the user changed it: keep their file and only add the line
`"countDefences": true,` to its entries named "Body armours" and "Shields" (right after the "name" line). Keep a backup of the file either way.

`config\crafting-bases.json` (the user's crafting projects) is not in this patch and must not be touched.

No data step: on its first start the app builds its game data again from the game's files by itself (the log says "Game data (Compendium): built
from the game's files in ... s"; about 16 s here).

- **Price check, rarity:** a search now keeps to the item's own rarity (rare against rare). Any / Normal / Magic / Rare at the top of the page changes
  it; "Search again" uses it. Normal searches the base alone.
- **Price check, item level:** "Item level at least", a tick and a number, on every item. It starts ticked at the item's own level when gear is searched as
  Normal, and unticked otherwise. On an item marked "Nothing notable", ticking it searches that base at that level or higher.
- **Totals count the implicit too**, as the trade site does (a Topaz Ring's 29% lightning implicit is in its total elemental resistance).
- **Weapons are compared by their total damage per second:** within 5% is "About as good"; each listing says "19% more DPS".
- **Body armours and shields** are searched when their defences and resistances together are high, whatever their lines' tiers. The number is
  `defenceBlockFloor` in `config\settings.json`, 100 when it is not set.
- **Quality:** the trade site counts defences at 20% quality, so a copied item under 20% is searched and compared at 20% (the page says so).
- **The tier slider** reaches T1 whatever the item level; a tier above it says the level it needs.
- **"This base only"** can be unticked on traps, charms and jewels.
- **Picking a modifier the item already has replaces it** (price check, crafting base and outcome editors) instead of showing an error.
- **New item:** a weapon base's tile shows its own damage range and damage per second (gold on the best of its class), with icons for high base damage
  (sword), low attack speed (hourglass) and high critical hit chance (crosshair).
- **Crafting bases:** a click on a price opens the trade search that gave it.
- **Live searches:** when the trade site refuses the app's own connection, the app opens the live search through the site's page in its own browser. A
  refused search tries again after 30 s, then waits longer each time, up to 10 minutes. The site can still refuse both.

### Patch of 2026-12-14 (made against POE-AIO-patch-2026-12-13) - price trend in the header, reduced lines, searches that keep their ticks

Apply it as the others. No file in `config` changes this time: leave the user's `config` and `data` folders as they are
(`config\crafting-bases.json`, the user's crafting projects, is never in a patch).

No data step: on its first start the app builds its game data again from the game's files by itself (the log says "Game modifiers: 29 groups read
from the game's tables, ... s"; about 10 to 20 s here).

- **The header's price tiles** show how much each price moved since the hourly pull before, beside the item's name: a green ▲ when it went up, a red
  ▼ when it went down. The tooltip's first line gives the two prices. The change is in the currency the tile's number is in.
- **"Reduced" modifiers can be picked** in the price check's modifier picker (for example "#% reduced Attribute Requirements" on a Khanda, grayed
  "no trade stat" before). They are filled in as "reduced" and searched as the trade site's own "increased" line, at most the value ("-15" finds -15 to
  -35). A copied rare or magic line below 0 is searched "at most" too. The crafting page still grays them, with a note saying so.
- **A resistance line can be ticked on its own:** the first price still counts resistance lines in their total; ticking a line after that searches the
  line itself beside any total, until it is unticked.
- **"Search again with the ticked lines" and Accurate search keep every ticked line:** they never drop a line when nothing is listed; the page says
  "none listed with every ticked line - untick one to widen the search".
- **"Search again" always searches** the base at the shown rarity and item level, also on a made item switched to Normal (its added line grays); the
  page says what it will look for ("Search again looks for ..."), or "Not searched yet".
- **Skill tree, Summary:** "Weapon set 1" and "Weapon set 2" tabs add each set's points into the headlines.

### Patch of 2026-12-14b (made against POE-AIO-patch-2026-12-14) - price history pop-up, the window comes forward on a price check

Apply it as the others. No file in `config` changes this time: leave the user's `config` and `data` folders as they are
(`config\crafting-bases.json`, the user's crafting projects, is never in a patch).

No data step. On its first start the app saves the price history in a new folder, `data\price-history` (made by the app itself), and fills in the
hours before it in the background from GGG's exchange history (web.poecdn.com, the same place the hourly prices come from, not the trade site), back to
the league's first trades: the log says "Price history: N pulls worked out from GGG's exchange history in ... s"; about a minute, about 1.6 MB read an
hour it fills, none of those older hours kept.

- **Price history pop-up:** each price tile in the header has a small chart button in its top right corner. It opens a pop-up with the item's price
  over time, in the tile's currency: the latest price, its change over the view, the high and low, and Hour, Day and Week views (the last 48 hours, 30
  days, 26 weeks), plus Table (the same points as rows). The line draws itself when it opens; pointing at the chart shows each point's price and change.
- **A price check brings the window to the front:** a copied item puts the app above any window covering it. The game keeps the keyboard, so the next
  Ctrl+C works at once; a minimized app stays minimized.

### Patch of 2026-12-15 (made against POE-AIO-patch-2026-12-14b) - price check with Greater Iron Runes, resistance totals without runes

Apply it as the others. No file in `config` changes this time: leave the user's `config` and `data` folders as they are
(`config\crafting-bases.json`, the user's crafting projects, is never in a patch). No data step.

- **"Price with Greater Iron Runes" button:** on a price check of armour or a weapon with sockets, a button under the search options prices the item
  as though each of its sockets held a Greater Iron Rune (18% increased Armour, Evasion and Energy Shield, or 18% increased Physical Damage), at 20%
  quality, and searches again at once; pressed again ("Price without runes") it goes back. The listings are compared the same way.
- **The figures line:** under the defence or DPS figures, a line gives the item at 20% quality without its runes, and with a Greater Iron Rune in
  each socket.
- **Resistance totals no longer count runes:** the trade site's own total resistance filters count rune lines, so a total is now searched as a
  weighted sum of the listings' own resistance lines (an all-elemental line counts three times); the compared line ends "runes not counted".

### Patch of 2026-12-15b (made against POE-AIO-patch-2026-12-15) - figure buttons, Send to crafting bases, Travel and Whisper on price check listings, stash stacks, quick rates

Apply it as the others. No file in `config` changes this time: leave the user's `config` and `data` folders as they are
(`config\crafting-bases.json`, the user's crafting projects, is never in a patch). No data step. One new file: `src\App\MainWindow.CreateBase.cs`.

- **Figure buttons on the price check:** above the "At least" boxes, each figure (Armour, Evasion, Energy Shield, DPS, Physical DPS, Elemental
  DPS) has one pill of equal buttons: as copied, at 20% quality with or without runes, with a Greater Iron Rune in each socket, and 90% of it (the
  first search). A click puts that number in the box (white = the one in the box); "Search again" searches it.
- **"Query is too complex" fixed:** rings, amulets, belts, jewels, charms and quivers (nothing on them can be a rune) are searched by the trade
  site's own resistance total again; items that can hold runes keep a trimmed weighted total.
- **"⚒ Send to crafting bases":** in the row of price buttons under the price, on every item the app knows the kind of. One press adds the item to
  Crafting bases as a base (its base, rarity, item level, sockets and ticked lines), opens that page with it picked and prices it (1 trade search).
- **Travel to hideout and Whisper on the price check's listings:** each listing has the two buttons under its price. A press fetches that listing
  again signed in (sign in on the Item search page first), then sends the trade site's Travel to Hideout or Direct Whisper; the line under the
  listing says what happened. An offline seller, or a refused whisper, puts the whisper on the clipboard to paste in the game's chat.
- **Stash tabs:** a currency-like tab is drawn as big cells in rows of 6, each stack priced as the whole stack ("for the stack of 7 · 0.2
  each"); a left drag moves a zoomed grid. Beside "Price check the tabs", a "Total" chip adds up every priced tab.
- **Title bar:** beside "Prices: Set 1", the two currencies of exalted / divine / chaos that "Prices in" did not pick, in the Price / Per orb /
  Ratio way. A price set that does not tick the Divine Orb no longer gets a Divine Orb tile added at its end.

### Patch of 2026-12-16 (made against POE-AIO-patch-2026-12-15b) - two prices on a price check, gold stars, Exact, Sellers, crafting odds, the belts' prices

Apply it as the others. No file in `config` changes this time: leave the user's `config` and `data` folders as they are
(`config\crafting-bases.json`, the user's crafting projects, is never in a patch; the new app reads an older one as it is). Twelve new files, all under
`src` (the zip puts them in place).

No data step, but the first start works for a minute or two in the background: it reads the game's modifiers again (about 20 seconds) and works the price
history out again (the log says "Price history: N pulls worked out ..."; the old history files are kept beside the new ones).

- **Undercut and Accurate price:** a price check shows two prices. The accurate one is the middle of the listings "About as good" as the item; the undercut
  is just under the cheapest one as good or better. A check reads up to 30 listings to find three about as good.
- **Gold stars are searched from the first check:** every gold-star line the "what counts" setting allows is ticked, whatever "Judge by" says.
- **Listings are graded by tier:** a line of the same tier is "as good", a higher tier better; weapons go by their damage per second.
- **Exact:** a button beside the pencil on each line and each pseudo total searches the full number or higher, not 90% of it. Pseudo totals have the
  pencil and the slider too.
- **Sellers:** in Settings (the cog), Price check: Both, Instant buyout or In person. It covers price checks, stash tabs and crafting bases.
- **Socket-bound augments** no longer count as sockets a Greater Iron Rune can go in.
- **"Query is too complex" fixed** on armour with a resistance total.
- **Crafting bases:** the ingredients are part of Outcomes. Every line of a case has its own currency, an essence's line fills its essence in, and each case
  shows its odds step by step and what it costs until it hits. "Any Gloves" can be held to one attribute (Any Str Gloves): a base saved before this
  patch has none, so pick it once and press Update.
- **Headhunter and Mageblood** in the title bar, not corrupted, searched once an hour each, with their own history pop-up.
- **Exchange prices** come from each item's busiest market, so an item with a thin exalted market no longer looks like it is crashing.

### Patch of 2026-12-17b (made against POE-AIO-patch-2026-12-16, takes the place of 2026-12-17) - build importer, loot filter editor, Waystones, tablets and the shop priced, the button over the game

Apply it as the others. No file in `config` changes this time: leave the user's `config` and `data` folders as they are
(`config\crafting-bases.json`, the user's crafting projects, is never in a patch). 84 new files, all under `src` (the zip puts them in place), nine of them
sounds (`src\Core\Filters\neversink\sounds`, from NeverSink's public files, MIT; the licences lie beside them and must stay there).

It is the whole 2026-12-17 patch with one fault in the loot filter put right, so it goes straight onto 2026-12-16; if 2026-12-17 is already in, copy this one over it
and build again. The fault: a filter could not be saved once a tablet had been moved to another bracket ("Not saved: N drops do not show as set"). Nothing the user had
set is lost: with this patch in, open the Loot filter page and press Save.

No data step. The app makes its own new files when they are needed (`config\loot-filter.json`, `config\overlay.json`, saved prices in `data`).

**Tell the user these two things before the first start:**
- *The page reader uses the mouse.* "Read the page open in game", and the button it puts over the game's stash, move the mouse over every slot of the open page and
  press Ctrl+C on each, only when the user presses the button. Nothing is clicked, bought or moved; moving the mouse, Esc or leaving the game stops it. GGG's rules on
  macros are strict, so using it is the user's own decision. Nothing else in the app does this. The button over the game can be turned off in Settings (the cog):
  "Price button over the game".
- *The game must run borderless or windowed*, not in exclusive full screen, or a button over it cannot be seen. The app looks at the picture on the screen; it never
  reads the game's memory.

- **Build importer** (Compendium, Skill tree, "Import a build..."): paste a Path of Building (PoE2) code or a link, pick one of Path of Building's saved builds, or
  open a .build file. One card per tree in the build; "Put it in the game" writes a .build file into the game's BuildPlanner folder, and asks before it writes over one.
  Meta gems cannot be held by the game's format: they are named on the card.
- **Weapon sets on the Skill tree:** a press on a set's counter lights its points. With Manifold Master taken there is a third set (Shift+click).
- **Loot filter** (a tab of its own): opens the filter the game uses and never writes over it; saved as a new file, "POE AIO - <name>.filter", which the user then picks
  in the game's options. Currency, uniques, wands, sceptres and staves lie in brackets to drag between, with an eye that hides a whole bracket; other gear has a line per
  base: from which item level or tier it shows, or none. Borders by item level in maps (82, 81, 79 and 80). Sounds, colours, beams and map icons per bracket. It can be
  changed in words too, typed or with F9. Moving a tablet or relic moves its normal, magic and rare ones; unique ones are with the uniques. If a change cannot come out
  right in the filter, the page names it and "Save without it" saves everything else. It reads NeverSink's newest filter from GitHub once a day, for renamed items. With no .filter file in the game's folder it says
  so: put one there first (FilterBlade's "Save to PC", or NeverSink's from GitHub).
- **Waystones priced:** open a page of them in the game and press "Read the page open in game" (Stash tabs). Each is priced by its own Monster Rarity, Effectiveness, Item
  Rarity and Pack Size. A full page takes 10 to 15 minutes the first time (the trade site allows about 30 searches in 5 minutes), then nothing for 3 hours.
- **Tablets priced** the same way: only those with all their uses left, against listings with all their uses left.
- **The user's own shop checked:** with a tab of the merchant's panel open, each item's asking price is held against what it goes for; only the wrong ones are marked, with
  the price to ask.
- **The button over the game** on those three pages: reads the page, gets the prices, then marks the items in the game itself. It stays while an item is hovered (the marks
  under the item's box go faint), and its x puts it away on that one page; the small eye left there brings it back.

### Patch of 2026-12-18 (made against POE-AIO-patch-2026-12-17b) - prices on the loot filter's bases, exceptional items always shown, unique bases with pictures, the button over the game says when it waits

Apply it as the others. No file in `config` changes: leave the user's `config` and `data` folders as they are (`config\crafting-bases.json`, the user's crafting
projects, is never in a patch). 27 files, all under `src`; 5 of them new (`src\Core\Filters\FilterBasePrices.cs`, `src\Core\Filters\FilterExceptional.cs`,
`src\App\Filter\FilterView.Prices.cs`, `src\Cli\FilterPricesCommand.cs`, `src\Cli\FilterWhyCommand.cs`). Nothing is removed.

No data step. The base prices are saved by the app itself in `data\filter-prices.json` the first time the user presses the button.

**Tell the user this before the first start:** "Refresh base prices" on the Loot filter page uses trade searches, and only when pressed: about 290 searches for every
base, which takes about 80 minutes, as it leaves 40% of the trade site's limit free for the user's own price checks. A stopped run carries on from where it stopped
("Resume base prices").

- **Base prices on the Loot filter page** ("Refresh base prices", beside the classes): each base is priced by the roll that makes it worth crafting on - martial weapons
  by 155%+ increased physical damage, wands by +3 to all spell skills (and +4 to their own type), staves +4 and +5, sceptres +4 to minion skills, foci +1 to spell skills,
  quivers by +1 to projectile skills and by flat physical damage, gloves by energy shield or flat physical damage, boots by 35% movement speed, helmets, body
  armours and shields by their top defence roll; belts are not priced. The price shows on each base's line and tile. A red dot marks a base worth
  over 5 chaos whose white ones are hidden in maps (on the base, its class and its kind).
- **Bases by type:** armour in sections by its defence; rings, amulets and belts as "Dropped by monsters" and "Not dropped by monsters"; the made rings, Breach belts and
  amulets that were missing are listed.
- **Table or Brackets** for weapons: a switch between the two views.
- **Wands, sceptres and staves** list every base in the Table, with no "from level 65" (they are the same base from level 1).
- **Uniques page:** 121 more bases (the game's own list of uniques that drop decides now). Each tile shows its base's picture; a click lists every unique that drops on it
  in the right panel, and the search finds a base by a unique's name ("Mageblood" finds the Utility Belt).
- **Exceptional items always show:** a white, magic or rare piece with 21% quality or more, or with the sockets NeverSink counts as exceptional, shows even where the
  user hid its base or its bracket.
- **Fixed:** a click on a base's bar no longer moves it up a bracket; the white words on a picked pill can be read; a click on the Loot filter tab while the app was still
  starting logged an error.
- **The button over the game** says "trade site limit, N s" while a run waits on the trade site, in place of "press to stop", and "Stopped" when a run was stopped.

### Patch of 2026-12-18b (made against POE-AIO-patch-2026-12-18) - a base split in two by item level with a right-click

Apply it as the others, on top of 2026-12-18. No file in `config` changes: leave the user's `config` and `data` folders as they are. 12 files, all under `src`; 1 of
them new (`src\Core\Filters\FilterSplit.cs`). Nothing is removed. No data step.

- **Right-click a base on the Loot filter page's Brackets view** (in maps) to split it in two by item level: boots, every martial weapon and talismans at 82,
  wands, staves and sceptres at 81, the other gear at 82. Each half is a tile of its own ("82+", "below 82") that can be dragged to any bracket. A right-click on a
  half joins the two again in that half's bracket; Ctrl+right-click puts the base back as the filter has it.
- A split on its own changes nothing on the ground: both halves start where the whole base was. A base set "from item level 75" keeps 75 to 81 in its bracket after
  the split; one set from 82 or over is split at that level.
- A click on a split base's bar in the Table view sets the whole base again (the split goes).

### Patch of 2026-12-18c (made against POE-AIO-patch-2026-12-18b) - hidden uniques priced, the 1.0 uniques on the Uniques page, filters the game always loads

Apply it as the others, on top of 2026-12-18b. No file in `config` changes: leave the user's `config` and `data` folders as they are. 24 files, all under `src`; 3
of them new (`src\Core\Filters\FilterUniquePrices.cs`, `src\Cli\FilterUniquesCommand.cs`, `src\Cli\FilterCompareCommand.cs`). Nothing is removed. No data step.

- **Loot filter, Uniques page: "Price hidden uniques (N)".** Only when pressed, it searches the trade site for every unique on a base the filter hides in maps
  (uncorrupted, the Sellers setting from the cog), one search each, paced like "Refresh base prices", and can be stopped and resumed. Each tile and the right
  panel then show the uniques' prices; a hidden base with a unique worth over 5 chaos gets a red dot, and the left list's Uniques too.
- **The uniques new in 1.0 are on the Uniques page.** A unique with no base in the game data takes the bases the trade site lists it on.
- **A saved filter always loads in the game.** A sound file the filter names that is not in the filter folder is left out of the saved file as a comment (the
  game refuses the whole filter otherwise), and the save says which. A base the game spells differently from FilterBlade's list ("Fist Of Kalguur",
  "Legacy of Edyrn's Tusks") is written the game's way, and the user's settings for it follow; a base the game does not have is never written.

### Patch of 2026-12-21 (made against POE-AIO-patch-2026-12-20b) - price brackets lit in the game, brackets down to 3 chaos, castle names

Apply it as the others, on top of 2026-12-20b. 10 changed files under `src` (none new), this file, and `GIT_UPDATES.md` and `pull-update.ps1`
(in every package, unchanged). No file in `config` changes: leave the user's `config` and `data` folders as they are. Nothing is removed. No data step. A copy already switched to GitHub
(`GIT_UPDATES.md`) needs no zip: its Update button takes the same changes.

**Tell the user before the first start:** a Waystone the price table prices at 40% or more of the notable price now gets a trade search of
its own as well (one search each; the window before a page is priced counts them).

- **Price brackets (Stash tabs page) light up:** a click on a bracket rings its items in the game over the open stash page and lights them on
  the app's grid, the rest dimmed; the step beside the game's button shows the bracket, and its arrows move to the next bracket that has items.
  A second click on the bracket puts it out and the rings go back to how they were.
- **More brackets:** at a notable price of 1 divine they are 100+, 50-100, 20-50, 10-20, 5-10, 3-5 and under 3 chaos (they stopped at
  "under 10" before).
- **The card counts the tab shown only** (it counted every tab read before, Waystones since used or corrupted among them).
- **Waystones worth a fair share of the notable price get their own search:** above; it caught one the table priced at 12 chaos that its own
  search put at 15.5.
- **Castle war:** the 33 Ezomyte castles carry their names from the game's list; a name stays with its castle when another faction takes it,
  and a name typed on the page still wins.

### Patch of 2026-12-20b (made against POE-AIO-patch-2026-12-19-catchup, takes the place of 2026-12-20) - the Update button, and the app on GitHub

Apply it as the others, on top of 2026-12-19-catchup - or on top of 2026-12-20 if that one is already in; either way no other patch is needed
first. It holds everything 2026-12-20 held (its section below says what that is: tablets, ordinary stash tabs, the Modifiers tab, the Castle war page
and its arrows, and more) and the Update button. 45 files under `src` (30 changed, 15 new), `README.md`, `.gitignore`, a new `LICENSE`, and in
`tools\friend` this file, `GIT_UPDATES.md` and `pull-update.ps1`. No file in `config` changes: leave the user's `config` and `data` folders as
they are. Nothing is removed. No data step.

**Tell the user before the first start:** the 2026-12-20 note below (the tablet table refreshes in the background with trade searches).

- **The app is on GitHub now** (public; the link is in `tools\friend\GIT_UPDATES.md`), and its updates are pushed there as they are made, in place
  of patch zips. After this patch is in and the app opens, ask the user, then do `GIT_UPDATES.md`'s "Once" part: it turns this folder into a git copy
  in place, keeping the user's settings and data.
- **The Update button** (title bar, beside the prices' Refresh). It shows only in a git copy, so it appears after the switch above. It looks at
  GitHub when the app starts and once an hour; "Update (3)" in teal means three updates wait. A press closes the app, runs `pull-update.ps1` in a
  window of its own (pull, build, open again: about a minute), and the app says on its next start what happened (also in `data\update.log`). It does
  not pull over a copy with changes of its own, nor while Claude runs the app's tools from the app's folder; a build that fails puts the copy back.
- `PoE2PriceTool.Cli update-check <app folder> [--fetch]` says where a copy stands against GitHub.

### Patch of 2026-12-20 (made against POE-AIO-patch-2026-12-19-catchup) - tablets priced by a table, ordinary stash tabs read, the Modifiers tab redone, the Castle war page and its arrows over the Atlas

Apply it as the others, on top of 2026-12-19-catchup. All of it is under `src` (42 files: 29 changed, 13 new), plus `README.md` and `.gitignore`. No
file in `config` changes: leave the user's `config` and `data` folders as they are. Nothing is removed. No data step. `README.md` now names
`tools\friend\GIT_UPDATES.md`: that is for later, when updates may come by git; it is not in this patch and not needed now.

**Tell the user before the first start:** the tablet table (below) refreshes its prices in the background with trade searches, at half the trade
site's limit, for the tablets on the stash tabs they have opened in the app.

- **The loot filter's Save works when pressed while the filter is still being made.** Only one save runs at a time; Save stays off and says it saves
  as soon as the filter is made and checked (before, a second press could fail with "Could not find file ...saving.tmp").
- **Tablets priced by a table.** A tablet on a page or tab is priced by its cell: its kind (Breach, Expedition, Delirium, Ritual, Overseer, Abyss,
  Temple, Irradiated), its rarity and which of the counted lines it has. A tablet's own price check asks only the counted lines it has, each from 90%
  of its roll. Only tablets with every use left are priced.
- **An ordinary stash tab can be read** (12 x 12, not only the Waystone and tablet pages and the shop), and the overlay's button shows on it too.
- **A price brackets card** takes the Notable card's place on a read page: five chips set from the user's notable price (for example 100+, 50-100,
  20-50, 10-20, under 10 chaos), each with its count; clicking one shows only those.
- **The Modifiers tab redone** (Compendium > Modifiers): every section listed one under another, prefixes and suffixes side by side as one-line rows
  with their tags, weight and how many tiers fall in the item level range; a range slider sets the item level from and to (a row with no tier inside
  is dimmed); a click opens the row's tiers under it. Every tag shows on a row (they wrap onto more lines).
- **The Castle war page** (Compendium > Castle war, for the Conquerors of Wraeclast event): GGG's public castle list, read every 5 minutes while the
  page or the arrows are on ("Read again" reads it at once). Pick "This is my castle", and "Head for it" on another castle.
- **Arrows over the Atlas** (switched on from the Castle war page; the game in windowed or borderless mode, like the other overlays): press "Mark your
  castle" and click the user's own castle on the Atlas; the other castles are then marked, or pointed to at the screen's edge. While heading for a
  castle only that one is drawn. If the marks miss the castles, press "Set the size" and click the castle it names. The overlay only reads the screen
  and the pointer; it never moves the mouse. It finds the castle again after a map by a picture it keeps at "Mark your castle".
- **The Waystone page reader passes by blank slots faster**, and the overlay rings every priced Waystone, each ring with its price; the arrows on
  the button narrow the rings to the dearer ones.
- **"About as good" listings are graded against the numbers in the At least boxes**, counted the way the clicked button counts them (with or without
  runes and quality); the card says which, for example "your box 667, runes counted".

### Patch of 2026-12-18j (made against POE-AIO-patch-2026-12-18i) - a rolling Waystone table refresh, a faster page read, the Waystone regex builder, crafting bases never set left out of the loot filter

Apply it as the others, on top of 2026-12-18i. No file in `config` changes: leave the user's `config` and `data` folders as they are. All of it is under `src`
(17 files: 13 changed, 4 new - `src\Core\Filters\FilterCrafting.cs`, `src\Core\Stash\WaystoneRegex.cs`, `src\Cli\WaystoneRegexCheck.cs` and
`src\App\Compendium\CompendiumView.WaystoneRegex.cs`). Nothing is removed. No data step.

- **The Waystone table refreshes a little at a time.** The background no longer redoes every search of the table after 6 hours; it redoes the oldest
  search one at a time, spread so that each search comes round about every 12 hours (with about 240 searches, one every 3 minutes). A search never
  made, and a search under the user's own Waystone pages once it is 12 hours old, still goes at once. A Waystone page uses a search up to 13 hours old.
- **The tracer's table price** no longer counts the Waystone's own search when it had one (`data\waystone-trace.jsonl`).
- **A faster page read.** Reading a Waystone page, the mouse waits 75 ms for the game's pop-up over a slot that looks empty (it waited about 170 ms):
  a page of one Waystone takes about 11 seconds where it took 16.
- **The Waystone regex builder** (Compendium > Regex, the "Waystone regex" button beside "+ New regex"). Set Item Rarity, Monster Rarity, Monster
  Effectiveness, Pack Size and Waystone Drop Chance at least, a tier from and to, a rarity and corrupted or not; it writes a regex for the game's
  search box (the stash, a vendor), with its length against the game's 250 characters, and Copy / Save as a card. A box left empty is not searched.
  `PoE2PriceTool.Cli waystone-regex-check` checks the regexes it writes.
- **Crafting bases never set are left out of the loot filter.** NeverSink's crafting section (the `endgame->normalcraft` rules) shows white and magic
  bases of its own choosing in maps. The made filter now hides the white and magic ones of those bases the user has no setting for in maps; rare ones,
  the chancing section and every base the user has set stay as they are. The Loot filter page shows these bases as not shown, so one click sets any of
  them back. After the build: open the Loot filter page, press "Save to the game" and reload the filter in the game.

### Patch of 2026-12-18i (made against POE-AIO-patch-2026-12-18h) - Waystones priced by their own numbers, a price table filled in the background

Apply it as the others, on top of 2026-12-18h. No file in `config` changes: leave the user's `config` and `data` folders as they are. All of it is under `src`
(9 files: 7 changed, 2 new - `src\Core\Pricing\WaystonesBackground.cs` and `src\Cli\WaystoneTraceCommand.cs`). Nothing is removed. No data step.

- **Waystones priced by their own numbers.** A Waystone's price is the median of the saved listings that are at least as good on Monster Rarity,
  Effectiveness and Item Rarity as it is. The table's searches sit at the foot of each band the numbers roll in (Monster Rarity 18, 23, 30, 36, 40,
  48, 50, 55, 60, 66 and 78; Effectiveness 13, 26 and 39; Item Rarity 10, 21, 34 and 50), so each Waystone falls in the search just under its own
  numbers. Pack Size is not searched (`PackSizeCounted` in `src\Core\Pricing\WaystonesTable.cs`).
- **The table fills in the background.** About a minute after POE AIO starts, it searches the table in the background with at most half of each
  trade-site limit, the user's Waystone pages first. Each search is redone after 6 hours, and then only listings it has not seen before are fetched.
  A Waystone page uses a search up to 7 hours old without searching again (it was 3 hours).
- **Outliers get a search of their own.** When too few saved listings are as good as a Waystone, it gets its own search, as before.
- **A tracer.** Each priced Waystone gets one line in `data\waystone-trace.jsonl`: its numbers, whether it is corrupted, how it was priced and the price.
  `PoE2PriceTool.Cli waystones-trace` counts them.

### Patch of 2026-12-18h (made against POE-AIO-patch-2026-12-18g) - Waystone table steps where the numbers fall, a Delete for a part of a base

Apply it as the others, on top of 2026-12-18g. No file in `config` changes: leave the user's `config` and `data` folders as they are. All of it is under `src`
(6 changed files, none new). Nothing is removed. No data step.

- **Waystone table steps.** The table's Effectiveness searches now start at 26 and 39 (they were 30 and 40) and its Pack Size searches at 20, 27 and 42
  (they were 20 and 30): the numbers Waystones roll gather in bands, and the old steps lay just above the bottom of a band, so e.g. a Waystone with
  Effectiveness 29 fell under no Effectiveness search at all and was priced "at least" what Monster Rarity alone goes for. 32 searches a tier at most
  (was 31). Saved table searches of the old steps are simply not used.
- **Delete a part of a base.** Loot filter page: a right-click on a part's tile (e.g. "Rattling Sceptre 81+ T4-5") opens the base's pop-up with a section
  "This tile" on top and a red "Delete this part" button. Each part listed in the pop-up has a red "Delete" (it was a small grey x). The red square X in
  the pop-up's corner only closes it. Ctrl+right-click on a part's tile still deletes it at once.
- Where two parts of one rarity overlap, the pop-up says which takes which drops (e.g. "the 81+ T4-5 part takes item level 81 and up, tiers 4 and 5, to Good").

### Patch of 2026-12-18g (made against POE-AIO-patch-2026-12-18f) - "About as good" listings must be of your tier on gold lines

Apply it as the others, on top of 2026-12-18f. No file in `config` changes: leave the user's `config` and `data` folders as they are. All of it is under `src`
(4 changed files, none new). Nothing is removed. No data step.

- **Tiers on gold lines.** On the Price check page a listing now counts as Worse when it is below your tier on a gold-star line of yours, on the
  resistance total standing in for your gold resistance lines, or on a line or total you pressed Exact on (e.g. your "Adds 10 to 19 Physical Damage" is
  T2 and the listing's is T3, or your resistances are tier 36-40 and the listing's total is 35). Before, such a listing could still land in "About as
  good" when its other lines were as good or better, which pulled the price down. A weapon whose DPS is better still counts as Better.
- The listing card shows a red line "Below your tier: ..." saying which line and both tiers.
- With no listing about as good, the price now reads "at least" the dearest of the cheapest listings read (it was their median).

### Patch of 2026-12-18f (made against POE-AIO-patch-2026-12-18e) - Waystones priced from one shared price table

Apply it as the others, on top of 2026-12-18e. No file in `config` changes: leave the user's `config` and `data` folders as they are. All of it is under `src`
(the manifest lists the files; the new one is `src\Core\Pricing\WaystonesTable.cs`). Nothing is removed. No data step.

- **The Waystone price table.** A Waystone page is no longer searched Waystone by Waystone. A fixed table of searches per tier (Monster Rarity, Effectiveness,
  Item Rarity and Pack Size, alone and together; 31 at most a tier) is searched only where a page's Waystones need it, kept 3 hours and shared by every page,
  so the next page takes few searches or none. Each Waystone is priced from the table's listings: the median of the cheapest listings at least as good on
  all four numbers, or, when fewer than 5 are, "at least" what the dearest search under it goes for. A Waystone checked by itself with Ctrl+C on the Price
  check page still gets its own search.
- The Waystone card has a Pack Size column.

### Patch of 2026-12-18e (made against POE-AIO-patch-2026-12-18d) - parts of a base, a minimum item level per base, exceptional looks by bracket

Apply it as the others, on top of 2026-12-18d. No file in `config` changes: leave the user's `config` and `data` folders as they are. All of it is under `src`
(the manifest lists the files; the new ones are `src\Core\Filters\FilterExceptionalLooks.cs`, `src\App\Filter\FilterView.BasePop.cs`,
`src\Cli\FilterExceptionalCommand.cs` and `src\Cli\FilterPartsCommand.cs`). Nothing is removed. No data step.

- **Parts of a base.** Loot filter page: a right-click on a base (its tile on Brackets, its row or a bar on Table) opens a pop-up with the base's settings.
  "Split out a part" puts the drops from an item level and/or a tier into a bracket of their own (e.g. magic and rare Dueling Wands of item level 82 and up,
  tier 4 and 5, in Jackpot). A part wins for the drops it covers; each part has an x to take it back. On Brackets a part is a tile of its own ("Dueling Wand
  82+ T4-5") that can be dragged; on Table it is a line under the base's row. Ctrl+right-click now puts a base back as the filter has it. Bases split by the
  old right-click (79/82) become parts when the app opens; nothing that drops changes.
- **Min item level.** Table: a box per base, "Min item level": no white, magic or rare one of that base below that level shows (maps and the campaign set
  apart). The box above the column sets every base below at once. Exceptional pieces still always show.
- **Exceptional looks.** An exceptional piece of a base in a shown bracket takes that bracket's look with a teal border; exceptional sockets (more sockets
  than the base rolls) have a red background, so they stand apart from exceptional quality. A base in Quiet or Hidden keeps the starting filter's look.
- After the patch, open the Loot filter page and press "Save to the game" once, then reload the filter in the game.

### Patch of 2026-12-18d (made against POE-AIO-patch-2026-12-18c) - superior gear follows its bracket, a label size, the smallest gold pile

Apply it as the others, on top of 2026-12-18c. No file in `config` changes: leave the user's `config` and `data` folders as they are. All of it is under `src`
(the manifest lists the files; the new ones are `src\Core\Filters\FilterSuperior.cs`, `src\Core\Filters\FilterLabels.cs`, `src\App\Filter\FilterView.Labels.cs`,
`src\Cli\FilterSuperiorCommand.cs` and `src\Cli\FilterLabelsCommand.cs`). Nothing is removed. No data step.

- **Superior gear follows its bracket.** A white, magic or rare piece with 1 to 20% quality now shows only where the same piece with no quality shows. The
  starting filter's rules that showed quality gear over its bracket (NeverSink's "salvagable" quality rules, the top quality flasks and charms) are written
  into the saved filter switched off, each marked "(off in POE AIO: a superior piece shows as its bracket shows it)". Exceptional pieces (21%+ quality, or a
  socket more than the base rolls) still always show.
- **Label size.** Loot filter page, left panel: "Label size" scales every label of the saved filter, 60% to 150% of the filter's own size (the game draws
  sizes 18 to 45, so above 100% the big labels stop growing at 45).
- **Smallest gold pile shown.** Two boxes, maps and campaign: the smallest pile of gold the filter shows. Empty keeps the filter's own (shown beside them).
- After the patch, open the Loot filter page and press "Save to the game" once, then reload the filter in the game, so the saved filter has the change.
