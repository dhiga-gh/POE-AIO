# POE AIO - take the updates from GitHub, build, open the app again (round 92).
# Dillon 12-20 UTC: "Okay, can you build something out so that there's like a refresh button, it just pulls from the GitHub."
# The app's Update button (title bar, beside the cog) starts a copy of this script and closes itself; the program's files cannot be built over while
# it runs. This script never pushes, never deletes a file git does not track (the user's config and data), and never pulls over a copy with changes
# of its own. A build that fails puts the copy back where it was (git reset --keep), so the source always matches the program that runs.
#
#   powershell -NoProfile -ExecutionPolicy Bypass -File pull-update.ps1 -Repo <app folder> -Exe <PoE2PriceTool.App.exe> [-AppPid <pid>] [-Config Release] [-DataDir <data folder>]
#   -NoStart: do not open the app at the end (the check of this script).
param(
    [Parameter(Mandatory = $true)][string]$Repo,
    [Parameter(Mandatory = $true)][string]$Exe,
    [int]$AppPid = 0,
    [string]$Config = 'Release',
    [string]$DataDir = '',
    [switch]$NoStart
)
$ErrorActionPreference = 'Stop'
$data = if ($DataDir) { $DataDir } else { Join-Path $Repo 'data' }
if (-not (Test-Path $data)) { New-Item -ItemType Directory -Force -Path $data | Out-Null }
$log = Join-Path $data 'update.log'
$resultFile = Join-Path $data 'update-result.json'
$script:from = ''
$script:to = ''

function Say([string]$words) {
    $line = (Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $words
    Add-Content -Path $log -Value $line -Encoding UTF8
    Write-Host $words
}

# Runs a program and returns its exit code and its words (output and errors together), without PowerShell turning git's progress lines into errors.
function Run([string]$file, [string[]]$arguments) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $file
    $psi.Arguments = ($arguments | ForEach-Object { if ($_ -match '[\s"]') { '"' + ($_ -replace '"', '\"') + '"' } else { $_ } }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $psi.WorkingDirectory = $Repo
    $psi.EnvironmentVariables['GIT_TERMINAL_PROMPT'] = '0'
    $p = [System.Diagnostics.Process]::Start($psi)
    $out = $p.StandardOutput.ReadToEndAsync()
    $err = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return @{ code = $p.ExitCode; text = ($out.Result + $err) }
}

function Finish([bool]$ok, [string]$words) {
    Say $words
    $result = [ordered]@{ ok = $ok; words = $words; from = $script:from; to = $script:to; at = (Get-Date).ToString('o') }
    $result | ConvertTo-Json | Set-Content -Path $resultFile -Encoding UTF8
    if (-not $NoStart) {
        if (Test-Path $Exe) { Start-Process -FilePath $Exe -WorkingDirectory (Split-Path $Exe) } else { Say "not opened again: $Exe is not there" }
    }
    if (-not $ok) { Start-Sleep -Seconds 8 }
    if ($ok) { exit 0 } else { exit 1 }
}

try { $Host.UI.RawUI.WindowTitle = 'POE AIO - updating' } catch { }
Say '---- POE AIO update'

if ($AppPid -gt 0) {
    Say 'Waiting for POE AIO to close...'
    $p = Get-Process -Id $AppPid -ErrorAction SilentlyContinue
    if ($p -and -not $p.WaitForExit(60000)) { $NoStart = $true; Finish $false 'POE AIO did not close within a minute: nothing was updated.' }
}

# The same checks as the button's, again now that the app is closed.
$script:from = (Run 'git' @('rev-parse', '--short', 'HEAD')).text.Trim()
$changed = (Run 'git' @('status', '--porcelain', '--untracked-files=no')).text.Trim()
if ($changed.Length -gt 0) { Finish $false ('Not updated: this copy has changes of its own (' + (($changed -split "`n" | Select-Object -First 3) -join '; ').Trim() + '). Ask Claude to take the update (tools\friend\GIT_UPDATES.md).') }
$outDir = Split-Path $Exe
# Round 147: the app's own assistant (its Claude Code, and the tools relay PoE2PriceTool.Mcp.exe it runs from the app's folder) is ended with the app,
# a moment after it. CLAUDE-CHOICE(update-wait-for-app-children): up to 20 s for every program from the app's folder to end before it counts as still
# running | IMPLIES: a Claude Code the user opened with the app's tools still stops the update, 20 s later than before.
$until = (Get-Date).AddSeconds(20)
do {
    $others = @(Get-Process -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $PID -and $_.Path -and $_.Path.StartsWith($outDir + '\', [System.StringComparison]::OrdinalIgnoreCase) })
    if ($others.Count -eq 0) { break }
    Start-Sleep -Milliseconds 500
} while ((Get-Date) -lt $until)
if ($others.Count -gt 0) { Finish $false ('Not updated: ' + (($others | ForEach-Object { $_.ProcessName }) -join ', ') + ' still runs from the app''s folder (close Claude, which uses the app''s tools), then press Update again.') }

Say 'Taking the updates from GitHub...'
$pull = Run 'git' @('pull', '--ff-only')
if ($pull.code -ne 0) { Finish $false ('Not updated: git pull did not go (' + (($pull.text.Trim() -split "`n") | Select-Object -Last 1).Trim() + ').') }
$script:to = (Run 'git' @('rev-parse', '--short', 'HEAD')).text.Trim()
if ($script:to -eq $script:from) { Finish $true 'Already up to date: nothing to build.' }
$count = (Run 'git' @('rev-list', '--count', "$($script:from)..$($script:to)")).text.Trim()
Say "Took $count update(s) ($($script:from) to $($script:to)). Building (about a minute)..."

$build = Run 'dotnet' @('build', (Join-Path $Repo 'src\App\PoE2PriceTool.App.csproj'), '-c', $Config, '-nologo', '-v', 'q')
if ($build.code -ne 0) {
    Add-Content -Path $log -Value (($build.text -split "`n") | Select-Object -Last 40) -Encoding UTF8
    $back = Run 'git' @('reset', '--keep', $script:from)
    $where = if ($back.code -eq 0) { "the copy went back to $($script:from), the version that runs" } else { 'the copy could not be put back: ask Claude' }
    $script:to = $script:from
    Finish $false "Not updated: the new version did not build ($where). The build's words are in data\update.log."
}
Finish $true "Updated: $count update(s) from GitHub ($($script:from) to $($script:to))."
