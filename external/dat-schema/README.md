# external/dat-schema - the community's description of the game's data tables

`schema.min.json` says, for every table in the game's `data/*.datc64` files, its columns in order, each column's type and the table it points at.
The tool uses it to decode the game's own modifier tables (Mods, Tags, Stats, BaseItemTypes, ItemClasses, Essences, SoulCores, ...) at launch
instead of scraping poe2db (Dillon 12-06 07:43: "I'd prefer if we can to pull it from the game files on launch, rather than have to scrape PUE 2DB").
It is data only: nothing in it is run.

- Source: https://github.com/poe-tool-dev/dat-schema/releases/download/latest/schema.min.json
  (release "Latest schema", tag `latest`; this asset uploaded 2026-11-29 11:15 UTC; the file's own `createdAt` 2026-11-29 11:15:38 UTC,
  `version` 7; the repo's main branch was at commit 962b7e0d "mapseriestiers (#262)", 2026-11-29).
- Downloaded 2026-12-06. SHA-256 `e0fb7662ce2bbdf1b600d042a0788abf5239a42a527acc4b2babd08b8a727b59` (matches the digest GitHub lists for the asset).
- Licence: MIT ("Copyright (c) 2021 Alexander Drozdov", poe-tool-dev/dat-schema LICENSE).
- One file covers both games: each table has `validFor` (1 = PoE1, 2 = PoE2, 3 = both); some tables are listed twice, once per game.
  Only the entries with bit 2 set describe PoE2's files. The same release also has `schema-poe2.min.json` (PoE2 only), not downloaded.
- On a new league's patch day the game's tables can change shape before this schema catches up: the proof tool prints, for every table,
  the row width in the file against the width the schema adds up to ("fits" or "MISMATCH"). A mismatch means a newer schema is needed.

Used by `tools/GameDataProof` (the read-only proof that decodes the tables).
