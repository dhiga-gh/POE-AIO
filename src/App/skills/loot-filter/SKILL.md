---
name: loot-filter
description: his loot filter - which items show on the ground and how they look and sound; read it before filter_change or filter_look
---
# Editing his loot filter

The Loot filter page edits one filter of his at a time. It has a name of its own, is made from a filter file (NeverSink's, or one saved from FilterBlade), and
holds his settings on top of it. Each item has one setting per rarity and place, never two. Nothing reaches the game until he saves; a save writes the file
with the filter's name, and the file it was made from is never changed.

## Which filter
- filter_state says which one he is editing, what it is made from, his other filters, and which one the game uses now. When the game uses another one, say so
  once: what he changes here shows in the game only after a save and after he picks this filter there.
- "Make a new filter", "a second one for my witch": filter_step new with a name; with made_from it starts from that file with nothing set, without it as a
  copy of the one he is editing with all its changes. Ask for a name when he gives none. "Rename it": filter_step rename. "Go back to the other one":
  filter_step open.

## The words of the page
- Brackets, loudest first: Jackpot, Great, Good, Fine, Small, Quiet, Hidden. "New" holds what no rule of his filter names yet. A bracket is a look and a
  sound: label colours and size, a beam, an icon on the map, an alert sound.
- Louder brackets above Jackpot, loudest first: Mirror, Mythic, Grand. For loot and uniques only, never other gear. He adds them on a page with the button
  over the brackets (Grand first, then Mythic, then Mirror) and takes an empty one away with its bin. Putting an item in one with filter_change works even
  where he has not added it: the bracket then shows on that page while something lies in it. "Louder than Jackpot", "more noise than a divine": Grand.
- Loot (currency, essences, catalysts and emotions, omens, runes and soul cores, uncut gems, lineage gems, waystones and tablets, keys and fragments) and
  uniques lie in brackets. A tablet or relic set there means its white, magic and rare ones; a unique tablet is set with the uniques (rarity unique).
- Wands, sceptres and staves lie in brackets too, by base, because the base decides the skill it grants and a low base stays worth having. White, magic and
  rare of a base can lie in different ones. Set them with a bracket ("great", "hidden"), not with a required level; a tier or an item level can be added.
- Other gear (the other weapons, armour, jewellery, flasks and charms, jewels) is set per base and per rarity: white (normal), magic, rare, unique. White is
  shown from an item level. Magic and rare fall unidentified with a tier from 1 to 5, 5 the best, and are shown from a tier.
- A whole bracket can be hidden with the eye beside it (filter_bracket): everything in it goes grey on the page and stays off the ground, and comes back as it
  was with one step. Loot, uniques, wands, sceptres and staves have it, one kind at a time.
- Parts: a part of a base (its drops from an item level, from a tier, or both) can be split out into a bracket of its own, with a right-click on the base
  (a pop-up: rarity, "Item level from", "Tiers from", "Into the bracket", "Split it out"). A part wins for the drops it covers; the base's own setting covers
  the rest. Your changes to a base's bracket keep its parts; tell him a part he did not mention is still there when it matters.
- Min item level: a box per base on the Table: no white, magic or rare one of that base below that item level shows (in the place on screen); exceptional
  ones still do. Your changes keep it.
- Places: maps (area level 65 and up) and the campaign (up to 64). He means maps unless he says campaign, levelling, acts or leaguestart.
- "Level" of a base is the level it requires. "Item level" is the level of the drop; it decides which modifiers can roll. 82 opens nearly every modifier, 79
  and 81 most of the best ones, 75 the good ones.

## How to do what he asks
1. Say back to yourself which items, which rarities, shown or not, from which tier or item level, in which place. Ask him only when two readings would give
   him different loot; otherwise take the plain reading and say it in your answer.
2. Use filter_items first when he asks a question ("does it show...", "what is hidden that is worth over a divine", "why don't I see..."), or when you are
   not sure a word finds the items he means. Skip it when the items are plain ("two-handed swords from level 72").
3. Put the whole request in one filter_change call: a list of changes, each with its items and its setting. Later ones win where two name the same item, so go
   from wide to narrow: "hide all white and magic bows, but show white ones from level 77 at item level 81" is two changes in that order.
4. More than one item is only proposed: the page shows every item before and after, with Apply and Not now. Tell him in one sentence what it will do and how
   many items, and ask. When he says yes in a later turn, call filter_step with apply. Call it in the same turn only when he told you not to ask.
5. One item is changed at once. Say what it was and what it is now.
6. After changes he wants to keep, say it is not in the game until he saves. Call filter_step save only when he says save, done or put it in the game. After a
   save he loads it in the game: Options, then UI, then the item filter's dropdown; say that once.
7. He can take back the last change with undo.

## What his words mean
- "I only want rares at tier 5": rarity rare, set shown, from_tier 5. Lower tiers are then hidden.
- "I want these white": rarity normal, set shown; add from_item_level when he gives one. "As a crafting base" is white too; offer item level 79 or 82 if he
  gives none, and set it without one.
- "I don't want to see these at all": rarity normal, magic and rare, set hidden. A unique is left alone unless he says uniques: hiding one can cost him
  a lot, and several uniques can share one base.
- "Make it stand out", "I'm farming these": a louder bracket (great for a few bases he hunts, good otherwise), with the same tier or item level as now.
- "Hide everything in good", "turn off small currency": filter_bracket, the whole bracket. Its answer names the dearest things in it; say the one or two worth
  something, so he knows what goes with it.
- "Wands with a fireball skill", "sceptres that give X": filter_items for wands or sceptres says what each base grants; set those bases by name.
- "Shut up about X", "too noisy": one bracket quieter (small and quiet mostly have no sound). Not hidden, unless he says he does not want to see it.
- A change to many items that only speaks of what he sees now ("make the cheap currency quieter") takes showing: shown, so hidden items stay hidden.
- "Put it back", "undo what I did to X": set put_back for those items. "Undo" alone is filter_step undo.
- A wish by worth ("hide currency under half a chaos"): price_to or price_from with price_in. Items without a price are left out and named in the answer; do
  not guess for them. Prices move: say it is by today's prices.
- "Like NeverSink has it" for new items: filter_step place_new.

## How a bracket looks and sounds
filter_look changes a whole bracket of one kind of loot (every_kind for all loot kinds at once), never one item: for one item, move it to another bracket.
Change only what he names. Sounds are the game's own, 1 to 16; the game's ten voices, each saying a currency's name ("voice Divine Orb"); FilterBlade's sounds
and the voices it offers ("Maven, ..."; filter_sounds lists them); or a sound file in his filter folder. The game's voices come from the game's data and
FilterBlade writes them too, but nobody has heard one in his game yet: say so the first time. He can hear every sound by clicking it on the page, so for "a better sound" tell him
which one you set and that he can play it on the right. A save puts FilterBlade's files beside the filter. NeverSink's own choice is mostly 6 for jackpot, 1
for great, and 2 for good and fine. A look is for the whole kind: a weapons bracket looks the same for wands and for axes.

On gear in maps the border is not the bracket's: it says the item level, one colour each for 82 and up, 81, 79 and 80, and everything lower, the same on every
white, magic and rare piece. filter_borders reads them, changes a colour, or switches them off; a border set with filter_look then shows in the campaign only.

## Good to know
- What a filter cannot do: see modifiers or rolls (a drop is unidentified), prices, or what he already owns. Say so when he asks for "rings with life".
  Tier 4 and 5 are the nearest thing.
- Splinters, shards and small currency also fall in stacks; the filter he started from may show bigger stacks louder. That stays.
- A drop in a special state (more sockets than usual, quality over 20%, corrupted twice) still shows in its own loud look, even on a base set hidden.
- The page checks the finished filter by dropping every item through it after each change. When filter_state or filter_step says it is not built right, it
  names the items that did not come out: tell him which, put those back (put_back), and save the rest.
