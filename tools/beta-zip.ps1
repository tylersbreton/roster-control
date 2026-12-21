# Zips the local beta (tools\beta.ps1's "Roster Control Beta" on the Desktop) to share with testers, without your data.
# Usage: .\tools\beta-zip.ps1 [-Source <beta folder>] [-Destination <folder for the zip>]
# - Leaves out the beta's data folder (your database, backups, cache and logs); stops if a database, log or backup turns
#   up anywhere else, and checks the finished zip again.
# - Deletes earlier beta zips it made in the same folder ("Roster Control Beta <date> <commit>.zip") once the new one is
#   written, so only the latest is there to share.
# - The zip holds one "Roster Control Beta" folder with a BUILD-INFO.txt for testers (what it is, how to run and update it).
# - Testers' copies keep their own data next to their RosterControl.exe and never update themselves. A newer zip copied
#   over an older copy can't touch its data (the zip has no data folder); BUILD-INFO.txt walks testers through it.
param(
    [string]$Source = (Join-Path ([Environment]::GetFolderPath("Desktop")) "Roster Control Beta"),
    [string]$Destination = [Environment]::GetFolderPath("Desktop")
)
$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
$Source = [IO.Path]::GetFullPath($Source).TrimEnd("\")
$Destination = [IO.Path]::GetFullPath($Destination)
if (-not (Test-Path (Join-Path $Source "RosterControl.exe"))) { throw "No beta build in $Source (run tools\beta.ps1 first)." }

# What the beta was built from (BUILD-INFO.txt, written by beta.ps1).
$infoPath = Join-Path $Source "BUILD-INFO.txt"
$info = if (Test-Path $infoPath) { Get-Content $infoPath -Encoding utf8 } else { @() }
function Get-Info([string]$key) {
    $line = $info | Where-Object { $_ -like "${key}:*" } | Select-Object -First 1
    if ($line) { ($line -replace "^${key}:\s*", "").Trim() } else { "" }
}
$built = Get-Info "Built"; $branch = Get-Info "Branch"; $commit = Get-Info "Commit"
if (-not $built) { $built = (Get-Item (Join-Path $Source "RosterControl.exe")).LastWriteTime.ToString("yyyy-MM-dd HH:mm") }
$short = ($commit -split " ")[0]
$name = "Roster Control Beta $($built.Substring(0, 10))$(if ($short) { " $short" }).zip"
$zipPath = Join-Path $Destination $name

# Everything but the data folder. Personal files anywhere else stop the script rather than being skipped quietly.
$personal = '\.(db|db-wal|db-shm|db-journal|sqlite|log|bak)$|(^|\\)(backups|cache|logs)\\'
$files = Get-ChildItem $Source -Recurse -File -Force | ForEach-Object {
    $rel = $_.FullName.Substring($Source.Length + 1)
    if ($rel -match '^data(\\|$)' -or $rel -ieq "BUILD-INFO.txt") { return }
    if ($rel -match $personal) { throw "Found $rel outside the data folder: it looks personal, so nothing was zipped. Move it, then run this again." }
    [pscustomobject]@{ Path = $_.FullName; Entry = "Roster Control Beta/" + ($rel -replace '\\', '/') }
}
if (-not ($files | Where-Object { $_.Entry -eq "Roster Control Beta/RosterControl.exe" })) { throw "RosterControl.exe is missing from the list." }

$readme = @(
    "Roster Control Beta"
    "Built:  $built"
    $(if ($branch) { "Branch: $branch" })
    $(if ($commit) { "Commit: $commit" })
    ""
    "A test version of Roster Control, before it's released."
    ""
    "To run it: unzip this folder somewhere you can write to (your Desktop or Documents, not Program Files) and open"
    "RosterControl.exe. If Windows says it protected your PC, choose More info, then Run anyway."
    ""
    "It keeps its own data in a ""data"" folder next to RosterControl.exe, separate from the regular Roster Control,"
    "and has a violet icon so you can tell them apart."
    ""
    "It doesn't update itself. For a newer beta:"
    "  1. Close Roster Control Beta."
    "  2. Extract the new zip anywhere, open the Roster Control Beta folder inside it and select everything there."
    "  3. Copy it into the Roster Control Beta folder you already use (the one with your data folder) and choose"
    "     Replace the files in the destination."
    "The new zip has no data folder, so your data stays as it is. Don't run the newly extracted copy itself: it starts"
    "with empty data of its own (your data is still safe in the old folder)."
    ""
    "Found a problem? Use Send feedback in the app."
) | Where-Object { $_ -ne $null }

New-Item -ItemType Directory -Force $Destination | Out-Null
$temp = "$zipPath.partial"
if (Test-Path $temp) { Remove-Item $temp -Force }
$zip = [IO.Compression.ZipFile]::Open($temp, [IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in $files) {
        [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $f.Path, $f.Entry, [IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
    $writer = New-Object IO.StreamWriter(($zip.CreateEntry("Roster Control Beta/BUILD-INFO.txt")).Open(), (New-Object Text.UTF8Encoding $false))
    try { $writer.Write(($readme -join "`r`n") + "`r`n") } finally { $writer.Dispose() }
} finally { $zip.Dispose() }

# Check the finished zip: no data folder, nothing personal.
$check = [IO.Compression.ZipFile]::OpenRead($temp)
try {
    $bad = $check.Entries | Where-Object { $_.FullName -match '^Roster Control Beta/data/' -or ($_.FullName -replace '/', '\') -match $personal }
    $count = $check.Entries.Count
} finally { $check.Dispose() }
if ($bad) { Remove-Item $temp -Force; throw "The zip held personal files ($($bad.FullName -join ', ')); it was deleted." }
Move-Item $temp $zipPath -Force

# Earlier beta zips this script made in the same folder go once the new one is in place, so only the latest is shared.
$older = Get-ChildItem $Destination -Filter "Roster Control Beta *.zip" -File |
    Where-Object { $_.Name -match '^Roster Control Beta \d{4}-\d{2}-\d{2}( [0-9a-f]+)?\.zip$' -and $_.FullName -ne $zipPath }
foreach ($old in $older) {
    Remove-Item $old.FullName -Force
    Write-Host "Deleted the earlier beta zip: $($old.Name)"
}

$mb = [math]::Round((Get-Item $zipPath).Length / 1MB)
Write-Host "Beta zip: $zipPath ($count files, $mb MB, no data folder)"
Write-Host "Built $built$(if ($branch) { " from $branch" })$(if ($commit) { " @ $commit" })"
