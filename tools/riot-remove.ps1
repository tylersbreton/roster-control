# Takes a player's Riot ID out of the games the server keeps, when they ask (docs/privacy/ says how to ask).
#
#   .\tools\riot-remove.ps1 "Name#TAG" na1          the Riot ID and its region (na1, euw1, kr, ...)
#   .\tools\riot-remove.ps1 -Puuid <puuid>          or Riot's id for the account, if you have it
#
# The games themselves stay, because the other nine players in each one didn't ask: the player's Riot ID and PUUID are
# replaced in every stored game, and in games stored later, and the app shows them as "Removed by user"
# (cloud/src/riot.js, POST /v1/admin/riot/remove). Their own copy of the app still finds them.
#
# The server only accepts this with its RIOT_ADMIN_TOKEN secret. The first run makes one: it's kept on this PC in
# %APPDATA%\RosterControl\riot-admin-token, encrypted for your Windows account, set as the RIOT_ADMIN_TOKEN repository
# secret, and the "Riot API key" workflow copies it into the Worker. -NewToken replaces it (say, on a new PC).
# Needs the GitHub CLI, signed in (winget install GitHub.cli; gh auth login).
param(
    [Parameter(Position = 0)][string]$RiotId,
    [Parameter(Position = 1)][string]$Region = 'na1',
    [string]$Puuid,
    [switch]$NewToken,
    [string]$Server = 'https://roster-control-meta.tyler-breton.workers.dev'
)
$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')

$tokenFile = Join-Path $env:APPDATA 'RosterControl\riot-admin-token'

function New-AdminToken {
    if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'Needs the GitHub CLI: winget install GitHub.cli, then gh auth login.' }
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    $token = -join ($bytes | ForEach-Object { $_.ToString('x2') })
    $token | gh secret set RIOT_ADMIN_TOKEN
    if ($LASTEXITCODE -ne 0) { throw 'Setting the RIOT_ADMIN_TOKEN secret failed (is gh signed in to this repository?).' }
    New-Item -ItemType Directory -Force (Split-Path $tokenFile) | Out-Null
    # DPAPI: only your Windows account on this PC can read it back.
    ConvertTo-SecureString $token -AsPlainText -Force | ConvertFrom-SecureString | Set-Content $tokenFile
    Write-Host 'Made a new admin token; copying it into the server (the "Riot API key" workflow)...'
    $started = (Get-Date).ToUniversalTime()
    gh workflow run riot-key.yml
    $run = $null
    for ($i = 0; $i -lt 20 -and -not $run; $i++) {
        Start-Sleep -Seconds 3
        $run = gh run list --workflow riot-key.yml --limit 5 --json databaseId,createdAt | ConvertFrom-Json |
            Where-Object { ([datetime]$_.createdAt).ToUniversalTime() -ge $started.AddSeconds(-5) } | Select-Object -First 1
    }
    if ($run) { gh run watch $run.databaseId | Out-Null }
    # The token step runs before the Riot key check, so an expired Riot key doesn't stop the token getting there.
    return $token
}

function Get-AdminToken {
    if ($NewToken -or -not (Test-Path $tokenFile)) { return New-AdminToken }
    $secure = Get-Content $tokenFile | ConvertTo-SecureString
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
    try { return [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

if ($Puuid) {
    $body = @{ puuid = $Puuid }
    $who = 'that account'
} else {
    $hash = if ($RiotId) { $RiotId.LastIndexOf('#') } else { -1 }
    if ($hash -le 0 -or $hash -eq $RiotId.Length - 1) { throw 'Give the Riot ID as "Name#TAG" (in quotes) and its region, or -Puuid.' }
    $body = @{ platform = $Region.ToLowerInvariant(); name = $RiotId.Substring(0, $hash).Trim(); tag = $RiotId.Substring($hash + 1).Trim() }
    $who = $RiotId
}

$token = Get-AdminToken
try {
    $reply = Invoke-RestMethod -Method Post -Uri "$Server/v1/admin/riot/remove" -ContentType 'application/json' `
        -Headers @{ Authorization = "Bearer $token" } -Body ($body | ConvertTo-Json)
} catch {
    $status = $_.Exception.Response.StatusCode.value__
    if ($status -eq 401) { throw 'The server refused the admin token. Run again with -NewToken to make a new one.' }
    if ($status -eq 503) { throw 'The server has no admin token yet: wait a minute for the workflow, or run again with -NewToken.' }
    if ($status -eq 404) { throw "No Riot account is called $who on $Region (or the server doesn't have the removal route yet)." }
    throw
}
Write-Host "Done: $who is now ""Removed by user"" in $($reply.games) stored game(s), and will be in games stored later." -ForegroundColor Green
