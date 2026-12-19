# Builds the Android app for Google Play: a release .aab signed with the upload key (Play re-signs it with the app
# signing key it keeps), for the internal testing track. -Apk builds a signed .apk instead, to try the release build on
# an emulator or a phone with adb before uploading. -Upload then puts the .aab on Play's internal testing track and
# rolls it out (tools/PlayUpload.cs, with the service account key in %USERPROFILE%\.rostercontrol\android\
# play-service-account.json), so testers' phones update from Play.
# Usage: .\tools\android-play.ps1 [-Apk | -Upload]
# Output: artifacts\android\<versionCode>\ (the .aab or .apk)
#
# The upload key is %USERPROFILE%\.rostercontrol\android\upload.jks (alias "upload"), its password in upload.pass next
# to it and again in upload.keypass; none of them is in the repo or OneDrive. Lost, the key can be reset through Play
# Console (Setup -> App signing), but keep a copy of all three somewhere safe.
# Version code: minutes since 2025-01-01 UTC, so each build is higher than the last (Play refuses a code it has seen);
# the version name is Directory.Build.props's version.
param([switch]$Apk, [switch]$Upload)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
if ($Apk -and $Upload) { throw "-Upload sends the .aab to Play: leave out -Apk." }

$keyDir = Join-Path $env:USERPROFILE ".rostercontrol\android"
$keystore = Join-Path $keyDir "upload.jks"
$passFile = Join-Path $keyDir "upload.pass"
# The same password again: apksigner reads one line per use of a file, so the key password needs a file of its own.
$keyPassFile = Join-Path $keyDir "upload.keypass"
if (-not (Test-Path $keystore) -or -not (Test-Path $passFile) -or -not (Test-Path $keyPassFile)) { throw "No upload key in $keyDir (upload.jks, upload.pass, upload.keypass)." }

$code = [int][Math]::Floor(([DateTime]::UtcNow - [DateTime]::new(2025, 1, 1, 0, 0, 0, [DateTimeKind]::Utc)).TotalMinutes)
$format = if ($Apk) { "apk" } else { "aab" }
$out = Join-Path $root "artifacts\android\$code"

dotnet publish src/RosterControl.Android/RosterControl.Android.csproj -c Release -f net10.0-android `
    -p:AndroidPackageFormat=$format -p:ApplicationVersion=$code `
    -p:AndroidKeyStore=true -p:AndroidSigningKeyStore="$keystore" -p:AndroidSigningKeyAlias=upload `
    -p:AndroidSigningKeyPass="file:$keyPassFile" -p:AndroidSigningStorePass="file:$passFile" `
    -o $out -nologo
if ($LASTEXITCODE -ne 0) { throw "Publish failed" }

$file = Get-ChildItem $out -Filter "*-Signed.$format" | Select-Object -First 1
if (-not $file) { throw "No signed .$format in $out" }
$branch = (git rev-parse --abbrev-ref HEAD).Trim()
$commit = (git rev-parse --short HEAD).Trim()
Write-Host "Built $($file.FullName)"
Write-Host "Version code $code, $branch @ $commit$(if (git status --porcelain --untracked-files=no) { ' + uncommitted changes' })"

if ($Upload) {
    $version = ([xml](Get-Content (Join-Path $root "Directory.Build.props"))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
    dotnet run tools/PlayUpload.cs upload $file.FullName "$code ($version)"
    if ($LASTEXITCODE -ne 0) { throw "Upload to Google Play failed" }
}
