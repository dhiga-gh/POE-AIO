# external - libraries the tool uses to read the game's own pictures

Dillon 12-06: "Let's go ahead and download that library. That way we can just like point the tool at the game and then pull all the images we need."
and "I'm planning on giving this to one friend, so maybe install this libggpk3 in the same folder because I'll package it all up and give it to him as well."

- `LibGGPK3/` - the source of LibGGPK3 (github.com/aianlinb/LibGGPK3, commit e5872fdd, 2026-04-16). Reads the game's packed files
  (Steam/Epic: `<game>\Bundles2\*.bundle.bin`).
- `LibGGPK3-release-v2.7.5/win-x64/win-x64/` - the same library built by its author (release v2.7.5). The tool needs four files from it:
  `LibBundle3.dll`, `SystemExtensions.dll`, `Pfim.dll` (turns the game's .dds pictures into ordinary images) and `oo2core.dll`
  (the decompressor the game's files need).

Licence: AGPL-3.0, and its readme adds that redistribution must stay open-source. Giving the packaged folder to a friend with this source
folder inside it keeps to that.

Proof that it works on this PC (12-06, VERIFIED): `tools/GameArtProof` opened the game's index (4,325,204 files, 13.7 s, 5 paths unreadable
and skipped) and saved the Divine, Exalted and Chaos orb icons (108x108) and a wand (80x236) as PNG, while the game was running.
Two things it needed:
- the index is opened with `parsePaths: false` and then `ParsePaths()`, because 5 of the game's paths do not parse and the default throws;
- the bundles are opened read-only and shared (`ReadOnlyBundles` in the proof). The library's own opener asks to write, which the running
  game refuses - and the tool must never change a game file.
Item pictures live under `art/2ditems/` (23,528 files: currency 2,062, armours 928, weapons 704, rings 214, ...).

## Path of Building Community (PoE2) - ported into the Skill tree page

The Compendium's Skill tree sub-tab (`src/App/SkillTree/web/tree-logic.js`, `tree.js`) re-writes in JavaScript parts of Path of Building Community
for PoE2 (github.com/PathOfBuildingCommunity/PathOfBuilding-PoE2; `Classes/PassiveSpec.lua`, `Classes/PassiveTree.lua`,
`Classes/PassiveTreeView.lua`, `TreeData/0_5/tree.lua`): the path rules, what is counted as a point, multiple-choice options, unlock constraints,
the frame per node kind and state, the arcs and which links are drawn. No calculations. MIT licence, "Copyright (c) 2016 David Gowor" - the notice
in full is at the top of `tree-logic.js`. The tree itself (data.json and its pictures) is GGG's own export, downloaded by the app from
github.com/grindinggear/poe2-skilltree-export into `data\skilltree`.
