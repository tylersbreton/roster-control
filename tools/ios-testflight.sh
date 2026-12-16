#!/usr/bin/env bash
# Builds the App Store .ipa and uploads it to TestFlight. Runs on the Mac, from the repository root: by the release
# workflow (self-hosted runner "roster-ios", for a version tag) or by tools/mac-ios.sh testflight (over ssh).
#
#   tools/ios-testflight.sh [version]
#
# version: the app version shown in the App Store (CFBundleShortVersionString), e.g. 1.12.0; defaults to
# Directory.Build.props. The build number is the UTC date and time (each upload needs a higher one).
#
# Needs what tools/mac-ios.sh signing set up (~/.appstoreconnect/rostercontrol/signing.env and its keychain) and the
# App Store Connect API key's ids in ~/.appstoreconnect/rostercontrol.env; neither is in the repo.
set -euo pipefail

VERSION="${1:-}"
VERSION="${VERSION#v}" # a tag name (v1.2.3) works too
BUILD="$(date -u +%y%m%d.%H%M)"
IPA=src/RosterControl.iOS/bin/Release/net10.0-ios/ios-arm64/publish/RosterControl.ipa

export DOTNET_ROOT="${DOTNET_ROOT:-$HOME/.dotnet}" PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 MSBUILDDISABLENODEREUSE=1
[ -f ~/.appstoreconnect/rostercontrol.env ] || { echo "Missing ~/.appstoreconnect/rostercontrol.env (ASC_KEY_ID, ASC_ISSUER_ID, APPLE_TEAM_ID)."; exit 1; }
[ -f ~/.appstoreconnect/rostercontrol/signing.env ] || { echo "Run tools/mac-ios.sh signing first."; exit 1; }
. ~/.appstoreconnect/rostercontrol.env
. ~/.appstoreconnect/rostercontrol/signing.env

# Build servers left by another session can't use the keychain once that session ends (codesign:
# errSecInternalComponent), so they're shut down first, and node reuse is off (above).
dotnet build-server shutdown >/dev/null 2>&1 || true
security unlock-keychain -p "$(cat "$SIGNING_KEYCHAIN_PASSWORD_FILE")" "$SIGNING_KEYCHAIN"

version_args=()
[ -n "$VERSION" ] && version_args=("-p:Version=$VERSION")
# IOS_ANY_XCODE=1 (mac-ios.sh testflight --any-xcode): Xcode was updated before .NET for iOS supports it. Skips .NET's
# Xcode version check; only for a minor Xcode update, until the matching ios workload is out.
if [ "${IOS_ANY_XCODE:-}" = 1 ]; then
    echo "Building with $(xcodebuild -version | head -1), skipping .NET's Xcode version check."
    version_args+=("-p:ValidateXcodeVersion=false")
fi
rm -rf src/RosterControl.iOS/obj/Release/net10.0-ios/ios-arm64/AppManifest.plist "$(dirname "$IPA")"
dotnet publish src/RosterControl.iOS -c Release -r ios-arm64 -nologo -v quiet ${version_args[@]+"${version_args[@]}"} -p:ApplicationVersion="$BUILD" \
    -p:CodesignKey="$DIST_IDENTITY" -p:CodesignProvision="$DIST_PROFILE" -p:CodesignKeychain="$SIGNING_KEYCHAIN" \
    -p:WidgetsProvision="${WIDGETS_DIST_PROFILE:-}"
xcrun altool --upload-app -f "$IPA" -t ios --apiKey "$ASC_KEY_ID" --apiIssuer "$ASC_ISSUER_ID"
echo "Uploaded ${VERSION:-the current version} (build $BUILD). App Store Connect emails when it's processed (usually 5–30 minutes); then it's in TestFlight."
