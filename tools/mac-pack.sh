#!/usr/bin/env bash
# Builds the Mac app (Apple Silicon) and packs it as a self-updating Velopack release. Runs on the Mac, from the
# repository root: by tools/mac-app.sh pack (over ssh) or a release's mac job.
#
#   tools/mac-pack.sh [version] [output folder]
#
# version defaults to Directory.Build.props's; the output (default artifacts/mac/Releases) gets
# RosterControl-osx-Portable.zip (the app to download), the update packages and releases.osx.json.
#
# Signed with the Developer ID Application certificate and notarized by Apple when signing.env has MAC_IDENTITY
# (tools/mac-app.sh developer-id-csr / developer-id-install, once). Without it the app is packed unsigned, which only
# opens on this Mac.
set -euo pipefail

VERSION="${1:-}"
VERSION="${VERSION#v}"
[ -n "$VERSION" ] || VERSION="$(sed -nE 's#.*<Version>([^<]+)</Version>.*#\1#p' Directory.Build.props | head -1)"
OUT="${2:-artifacts/mac/Releases}"
PUBLISH=artifacts/mac/publish

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 MSBUILDDISABLENODEREUSE=1
[ -f ~/.appstoreconnect/rostercontrol.env ] && . ~/.appstoreconnect/rostercontrol.env
[ -f ~/.appstoreconnect/rostercontrol/signing.env ] && . ~/.appstoreconnect/rostercontrol/signing.env

rm -rf "$PUBLISH"
dotnet publish src/RosterControl.Desktop -c Release -r osx-arm64 --self-contained -nologo -v quiet \
    -p:Version="$VERSION" -p:PublishReadyToRun=true -p:DebugType=none -o "$PUBLISH"
dotnet tool restore >/dev/null

# The bundle's Info.plist (vpk's own lacks the category, the minimum macOS and the copyright).
mkdir -p artifacts/mac
cat > artifacts/mac/Info.plist <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleExecutable</key><string>RosterControl</string>
  <key>CFBundleIconFile</key><string>roster.icns</string>
  <key>CFBundleIdentifier</key><string>com.tylersbreton.rostercontrol.mac</string>
  <key>CFBundleName</key><string>Roster Control</string>
  <key>CFBundleDisplayName</key><string>Roster Control</string>
  <key>CFBundlePackageType</key><string>APPL</string>
  <key>CFBundleShortVersionString</key><string>$VERSION</string>
  <key>CFBundleVersion</key><string>$VERSION</string>
  <key>LSApplicationCategoryType</key><string>public.app-category.utilities</string>
  <key>LSMinimumSystemVersion</key><string>14.0</string>
  <key>NSHighResolutionCapable</key><true/>
  <key>NSPrincipalClass</key><string>NSApplication</string>
  <key>NSHumanReadableCopyright</key><string>Roster Control isn't endorsed by Riot Games.</string>
</dict>
</plist>
PLIST

args=(pack -u RosterControl -v "$VERSION" -p "$PUBLISH" -e RosterControl -o "$OUT" --noInst
    --packTitle "Roster Control" --packAuthors tylersbreton
    -i src/RosterControl.Desktop/Assets/Mac/roster.icns --plist artifacts/mac/Info.plist)
if [ -n "${MAC_IDENTITY:-}" ]; then
    # Build servers from another session can't use the keychain (codesign: errSecInternalComponent).
    dotnet build-server shutdown >/dev/null 2>&1 || true
    security unlock-keychain -p "$(cat "$SIGNING_KEYCHAIN_PASSWORD_FILE")" "$SIGNING_KEYCHAIN"
    # notarytool reads the App Store Connect key through a profile in the signing keychain (saved once).
    if ! xcrun notarytool history --keychain-profile RosterControl --keychain "$SIGNING_KEYCHAIN" >/dev/null 2>&1; then
        xcrun notarytool store-credentials RosterControl --keychain "$SIGNING_KEYCHAIN" \
            --key ~/.appstoreconnect/private_keys/AuthKey_"$ASC_KEY_ID".p8 --key-id "$ASC_KEY_ID" --issuer "$ASC_ISSUER_ID"
    fi
    args+=(--signAppIdentity "$MAC_IDENTITY" --signEntitlements tools/mac/RosterControl.entitlements
        --keychain "$SIGNING_KEYCHAIN" --notaryProfile RosterControl)
else
    echo "No MAC_IDENTITY in signing.env: packing unsigned (opens on this Mac only)."
fi
dotnet vpk "${args[@]}"
echo "Packed Roster Control $VERSION for Mac in $OUT"
