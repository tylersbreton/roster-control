# Local beta of the Windows app: builds the code checked out right now (current branch, uncommitted changes included)
# and puts it in "Roster Control Beta" on the Desktop, or -Destination.
# Usage: .\tools\beta.ps1 [-Destination <folder>]
# - The beta keeps its own data: the "data" folder next to RosterControl.exe is never touched by an update, and it is
#   separate from any release copy's data.
# - It never updates itself (it isn't a Velopack install), so a public release can't replace it.
# - Violet icon and "Roster Control Beta" in the title (BetaBuild in RosterControl.Desktop.csproj).
param([string]$Destination = (Join-Path ([Environment]::GetFolderPath("Desktop")) "Roster Control Beta"))
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$Destination = [IO.Path]::GetFullPath($Destination)

# Files in use can't be replaced: the beta must be closed first.
$running = Get-Process RosterControl -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($Destination + "\", [StringComparison]::OrdinalIgnoreCase) }
if ($running) { throw "Roster Control Beta is running (process $($running.Id -join ', ')). Close it, then run this again." }

$branch = (git rev-parse --abbrev-ref HEAD).Trim()
$commit = (git rev-parse --short HEAD).Trim()
$dirty = [bool](git status --porcelain --untracked-files=no)

$out = Join-Path $root "artifacts/beta/publish"
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
# Own bin/obj folders (artifacts/beta/build): sharing src\*\bin\Release with release builds lets the beta icon carry
# over into them, because the icon swap doesn't invalidate incremental builds.
dotnet publish src/RosterControl.Desktop/RosterControl.Desktop.csproj --artifacts-path (Join-Path $root "artifacts/beta/build") `
    -c Release -r win-x64 --self-contained true -p:BetaBuild=true `
    -p:PublishSingleFile=false -p:PublishReadyToRun=true -p:DebugType=none -o $out
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }
$devData = Join-Path $out "data"
if (Test-Path $devData) { Remove-Item $devData -Recurse -Force }
# Debug symbols (libSkiaSharp.pdb and libHarfBuzzSharp.pdb come with the packages, about 100 MB): not needed to run it.
# The mirror below then removes them from the beta too.
Get-ChildItem $out -Filter *.pdb -File | Remove-Item -Force

# Mirror the new build in, leaving the beta's data folder alone (robocopy keeps excluded folders under /MIR).
New-Item -ItemType Directory -Force $Destination | Out-Null
robocopy $out $Destination /MIR /XD (Join-Path $Destination "data") /XF BUILD-INFO.txt /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "Copying into $Destination failed (robocopy $LASTEXITCODE)" }
$global:LASTEXITCODE = 0

$info = @(
    "Roster Control Beta"
    "Built:  $(Get-Date -Format 'yyyy-MM-dd HH:mm')"
    "Branch: $branch"
    "Commit: $commit$(if ($dirty) { ' + uncommitted changes' })"
    ""
    "Your beta data is in the data folder here, separate from the release copy. This copy doesn't update itself;"
    "ask for a new beta build to get newer code."
)
$info | Set-Content (Join-Path $Destination "BUILD-INFO.txt") -Encoding utf8
Write-Host "Beta: $Destination ($branch @ $commit$(if ($dirty) { ', uncommitted changes included' }))"
