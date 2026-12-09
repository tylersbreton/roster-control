# Renews the Riot API key the server uses (a development key lasts 24 hours; a production key until it's regenerated).
#
#   .\tools\riot-key.ps1
#
# Get the key from developer.riotgames.com (Regenerate API Key), run this and paste it when asked: it isn't shown, saved
# on this PC or kept in the shell's history. It becomes the RIOT_API_KEY repository secret, and the "Riot API key"
# workflow (.github/workflows/riot-key.yml) copies it into the Cloudflare Worker and checks that Riot accepts it; this
# waits for that and says how it went. Needs the GitHub CLI, signed in (winget install GitHub.cli; gh auth login).
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'Needs the GitHub CLI: winget install GitHub.cli, then gh auth login.' }

$secure = Read-Host 'Riot API key (RGAPI-...)' -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try { $key = ([Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)).Trim() }
finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
if ($key -notmatch '^RGAPI-[0-9A-Fa-f-]{36}$') { throw "That doesn't look like a Riot API key (RGAPI- and 36 more characters)." }

# Through standard input, so the key never appears on a command line.
$key | gh secret set RIOT_API_KEY
if ($LASTEXITCODE -ne 0) { throw 'Setting the RIOT_API_KEY secret failed (is gh signed in to this repository?).' }
Remove-Variable key

$started = (Get-Date).ToUniversalTime()
gh workflow run riot-key.yml
if ($LASTEXITCODE -ne 0) { throw 'Starting the "Riot API key" workflow failed.' }

# The new run takes a moment to appear.
$run = $null
for ($i = 0; $i -lt 20 -and -not $run; $i++) {
    Start-Sleep -Seconds 3
    $runs = gh run list --workflow riot-key.yml --limit 5 --json databaseId,createdAt | ConvertFrom-Json
    $run = $runs | Where-Object { ([datetime]$_.createdAt).ToUniversalTime() -ge $started.AddSeconds(-5) } | Select-Object -First 1
}
if (-not $run) { throw 'The workflow run didn''t appear; check the Actions tab on GitHub.' }

gh run watch $run.databaseId --exit-status
if ($LASTEXITCODE -eq 0) {
    # A new secret takes a minute or two to reach every one of Cloudflare's locations; until then some requests still
    # carry the old key and the app says Riot lookups aren't available.
    Write-Host 'Done: the server has the new key and Riot accepts it. Give it a minute or two to reach every server, then press Refresh in the app.' -ForegroundColor Green
} else {
    Write-Host "The workflow failed: run 'gh run view $($run.databaseId) --log-failed' to see why (an expired or mistyped key?)." -ForegroundColor Red
    exit 1
}
