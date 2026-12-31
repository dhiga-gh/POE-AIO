# POE AIO - taking updates from GitHub (for Claude)

The app's code is at **https://github.com/dhiga-gh/POE-AIO** (public). Its updates are pushed there as they are made; this file says how your user's copy takes them,
in place of the patch zips that were sent before. Ask your user before each install, as you normally would.

Your user's own files are never in the repository: its `.gitignore` keeps out everything but the program - `config\settings.json` and his
other settings, searches and crafting projects, `data\` (caches, history, logs), the build output and the shortcuts. A pull never touches them.
The repository does hold three shared lists in `config\` (`mod-categories.json`, `notable-affixes.json`, `unique-lines.json`); see step 3.

## Once: turn the copy from the zip into a git copy, in the same folder

Needs git: `git --version` (if it is missing: `winget install Git.Git`). Work in the app's folder (the one holding `src`, `external`,
`config` and `PoE2PriceTool.slnx`), with the app closed.

1. Keep a copy of his settings first: copy the folder's `config` to `config.before-git` beside it.
2. Take the program from GitHub:
   ```powershell
   git init
   git remote add origin https://github.com/dhiga-gh/POE-AIO
   git fetch origin
   git checkout -f -B main origin/main
   ```
   This writes the program's files as they are on GitHub over the ones from the zip. Files git does not track stay as they are
   (`config\settings.json`, his other config, `data\`, the shortcuts, `MANIFEST.json`, the build in `src\*\bin`).
   Then `git clean -n src`: it lists program files under `src` that GitHub no longer has (left from older patches; the build would
   still compile them). If it lists any, `git clean -f src` deletes those only (never `-x`: the build output and his files are ignored
   and stay).
3. The three shared lists now hold the repository's entries. If your user had changed them (the app's assistant can add entries),
   his version is in `config.before-git`: compare, and add his own entries back (each file is a list of entries by name).
4. Build: `dotnet build src\App\PoE2PriceTool.App.csproj -c Release` - it should end with "Build succeeded" and 0 errors. The shortcuts keep
   working: the program is still `src\App\bin\Release\net10.0-windows\PoE2PriceTool.App.exe`.
5. Start it, and check the window opens and a price check works (FRIEND_SETUP.md, "Check it works").

## Each update

**The app's Update button** (in the title bar, beside the prices' Refresh; it shows only in a git copy). It looks at GitHub when the app
starts and once an hour; "Update (3)" in teal means three updates wait. A press closes the app, runs `tools\friend\pull-update.ps1` in a
window of its own (pull, build, open again: about a minute) and the app says on its next start what happened (also in `data\update.log`).
The button does not pull when the copy has changes of its own to tracked files (a shared list in `config\` the assistant changed) or when
a Claude Code your user opened himself uses the app's tools (`PoE2PriceTool.Mcp.exe` runs from the app's folder): its words say so, in the
line at the bottom of the window. The app's own assistant (the Claude Code the app starts by itself, with the same relay) does not count since
round 147: it ends with the app. **A copy older than round 147** stopped at "Close Claude" on every press while that assistant ran: take the
updates by hand once (below), and the button works from then on. A build that fails puts the copy back where it was. In those cases, or by hand:

With the app closed, in the app's folder:
1. `git pull --ff-only`
   - If git says local changes to a `config\*.json` would be overwritten (your user's own entries in a shared list):
     `git stash`, then `git pull --ff-only`, then `git stash pop`. If `stash pop` reports a conflict, keep both sides' entries in that
     JSON file, then `git reset` and `git stash drop`.
2. Build again (step 4 above) and start it.

What changed: `git log --oneline -15` (each commit says what it does).

## Never
- `git push` - the repository is its author's; your user only takes updates.
- `git clean -x`, or `git reset --hard` with his config changed - the first deletes his settings and data, the second his own entries.

## A new PC
`git clone https://github.com/dhiga-gh/POE-AIO C:\Games\POE-AIO` (any folder outside OneDrive), copy `tools\friend\settings.default.json` to `config\settings.json`
(the app keeps its files in its own folder only when that file is there), then FRIEND_SETUP.md from its step 2.
