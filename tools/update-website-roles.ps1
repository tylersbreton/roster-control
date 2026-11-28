# Refreshes the website randomizer's role data (docs/randomizer/roles.json) from Meraki Analytics. Part of every
# release, with the screenshots: update-readme-screenshots.ps1 runs it.
# Meraki's document can't be read from a browser (no CORS) and is ~13 MB, so the site gets this small copy instead:
# Data Dragon champion id -> the roles the champion is usually played in. Champions released later than the last
# refresh simply have no role on the site until the next release.
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$target = Join-Path $root "docs/randomizer/roles.json"

$url = "https://cdn.merakianalytics.com/riot/lol/resources/latest/en-US/champions.json"
Write-Host "Downloading champion positions from Meraki Analytics..."
$json = (Invoke-WebRequest -Uri $url -UseBasicParsing -TimeoutSec 120).Content
$data = $json | ConvertFrom-Json

$names = @{ TOP = "TOP"; JUNGLE = "JUNGLE"; MIDDLE = "MIDDLE"; MID = "MIDDLE"; BOTTOM = "BOTTOM"; BOT = "BOTTOM"; ADC = "BOTTOM"; SUPPORT = "SUPPORT"; UTILITY = "SUPPORT" }
$roles = [ordered]@{}
foreach ($champion in ($data.PSObject.Properties | Sort-Object Name)) {
    $positions = @($champion.Value.positions | ForEach-Object { $names["$_".ToUpperInvariant()] } | Where-Object { $_ } | Select-Object -Unique)
    if ($positions.Count -gt 0) { $roles[$champion.Name] = $positions }
}
if ($roles.Count -lt 100) { throw "Only $($roles.Count) champions had positions; not overwriting $target" }

# One champion per line keeps the diffs readable.
$lines = $roles.Keys | ForEach-Object { '    "' + $_ + '": [' + (($roles[$_] | ForEach-Object { '"' + $_ + '"' }) -join ", ") + ']' }
$text = "{`n" +
    '  "source": "Meraki Analytics (https://www.merakianalytics.com/), champion positions",' + "`n" +
    '  "updated": "' + (Get-Date -Format "yyyy-MM-dd") + '",' + "`n" +
    "  `"roles`": {`n" + ($lines -join ",`n") + "`n  }`n}`n"
New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
[IO.File]::WriteAllText($target, $text, (New-Object Text.UTF8Encoding $false))
Write-Host "Wrote roles for $($roles.Count) champions to docs\randomizer\roles.json"
