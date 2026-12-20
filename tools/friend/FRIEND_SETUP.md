# POE AIO - setup instructions for Claude

You are setting up **POE AIO**, a Path of Exile 2 companion app for Windows (C# / .NET 10 / WPF), on your user's PC. A friend of his wrote it with
Claude and sent this zip. Everything the app needs to build is in this folder; this file says what to install, the steps, and how to check it works.
Ask your user before each install, as you normally would.

**Time:** about 30-45 minutes in all - about 10 for the installs, 3 for the first build, 2-5 for the first start (it reads the game's files),
then the voice model (466 MB) downloads the first time voice is used, depending on the internet speed.

## What it needs

| Thing | Why | How |
|---|---|---|
| Windows 10 or 11, 64-bit | the app is a Windows desktop app | - |
| .NET 10 SDK (10.0.100 or later) | to build it | `winget install Microsoft.DotNet.SDK.10` (or https://dotnet.microsoft.com/download/dotnet/10.0) |
| Microsoft Edge WebView2 Runtime | the trade site and web pages inside the app | already part of Windows 11; on Windows 10: `winget install Microsoft.EdgeWebView2Runtime` |
| Path of Exile 2, installed through Steam or Epic | the app reads the game's own files for items, modifiers, skills and art | already installed. The standalone client (Content.ggpk) is not read yet |
| Path of Building 2 (optional) | the unique items' lines | the app finds it in the usual places (its installer's folder, Program Files, or a portable copy one folder deep in Downloads, Desktop, Documents or %LOCALAPPDATA%\Programs). If it is elsewhere, the app fetches the same files from Path of Building's GitHub instead - nothing to set |
| Claude Code (optional) | the in-app assistant (voice and typed questions) | your user's own Claude Code, signed in to his own Claude account. The app runs `claude` from %USERPROFILE%\.local\bin\claude.exe or the PATH |

NuGet packages (restored by the build, nothing to do): Microsoft.Web.WebView2 1.0.4370.26, ModelContextProtocol 2.4.1, NAudio 3.3.0,
Whisper.net 1.9.1 and Whisper.net.Runtime 1.9.1. Bundled in `external\`: LibGGPK3 2.7.5 (reads the game's files; AGPL-3.0, its source is in
`external\LibGGPK3`) and the community dat-schema (MIT). Licences: `external\README.md`.

## Steps

1. **Place the folder.** Unzip so the app lives in a folder of its own, for example `C:\Games\POE-AIO\` (it should contain `src`, `external`,
   `config` and `PoE2PriceTool.slnx`). Avoid a OneDrive-synced folder: the app writes its caches beside it.
2. **Install the .NET 10 SDK** (table above) and check with `dotnet --version` (10.0.x).
3. **Build** from that folder:
   `dotnet build src\App\PoE2PriceTool.App.csproj -c Release`
   It should end with "Build succeeded" and 0 errors. The program is then `src\App\bin\Release\net10.0-windows\PoE2PriceTool.App.exe`.
4. **Make two shortcuts** named "POE AIO" to that .exe, so your user never has to dig for it: one in this folder (beside `src`) and one on
   the desktop. In PowerShell, from this folder:
   ```powershell
   $exe = (Resolve-Path 'src\App\bin\Release\net10.0-windows\PoE2PriceTool.App.exe').Path
   $ws = New-Object -ComObject WScript.Shell
   foreach ($p in @((Join-Path (Get-Location) 'POE AIO.lnk'), (Join-Path ([Environment]::GetFolderPath('Desktop')) 'POE AIO.lnk'))) {
     $l = $ws.CreateShortcut($p); $l.TargetPath = $exe; $l.WorkingDirectory = Split-Path $exe; $l.IconLocation = "$exe,0"; $l.Save(); "made $p"
   }
   ```
   Builds always go to that same path, so the shortcuts keep working after every patch.
5. **First start:** run it. The first start reads the game's files (a few minutes; the window says what it is doing) and writes its settings into
   `config\` and its caches into `data\` inside this folder (it stays in this folder because `config\settings.json` is here - keep that
   file). Then, on the **Settings** page, your user sets:
   - **Account name** - his Path of Exile account name with its #number (for whispers and his public stash tabs);
   - **League** - the league he plays;
   - **Game folder** - leave empty: the app finds the game by itself. Only if it says it can't, point it at the Path of Exile 2 folder (the one
     holding `Bundles2`).
6. **Trade site sign-in:** on the **Item search** page your user signs in to pathofexile.com himself, in the app's own browser. The sign-in is kept
   in `%LOCALAPPDATA%\PoE2PriceTool\webview2\`. Never type his password for him.
7. **Voice (optional):** the first use of voice (the F9 key by default) downloads the speech model (ggml-small.en, 466 MB, from Hugging Face)
   into `data\whisper\`.

## Check it works

- The window opens and the Compendium page lists modifiers, uniques and skills (that means the game's files were read).
- Copy an item in game with Ctrl+C and press the price check key: a price check appears. (The trade site allows only a few searches a minute;
  going over it locks the account out for a few minutes, so don't test with many searches in a row.)
- Problems: `data\log.txt` (everything the app reports) and `data\errors.jsonl` (each error with what led to it).

## Good to know

- `config\` holds his settings; `data\` holds caches and history. Both stay when a patch is applied.
- One copy runs at a time; starting it again brings the window to the front.
- Updates come from the app's GitHub repository: `tools/friend/GIT_UPDATES.md` says how to take them (a `git pull`, then build again, step 3).
  The older way, a patch zip with its own `PATCH_INSTRUCTIONS.md`, is no longer sent.
- `MANIFEST.json` (in a copy made from a zip) lists every file of that copy with its SHA-256; git does not need it.
