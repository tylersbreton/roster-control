#!/usr/bin/env bash
# Builds and runs the iOS app on the Mac (from Windows Git Bash or any shell with ssh).
#
#   tools/mac-ios.sh sync                      copy the working tree to the Mac (no .git, bin, obj)
#   tools/mac-ios.sh build                     sync, then build for the simulator
#   tools/mac-ios.sh run ["iPhone Duo"]        build, install and launch in a simulator (default: iPhone Duo)
#   tools/mac-ios.sh shot <out.png> [device]   screenshot a running simulator
#   tools/mac-ios.sh log [device]              print the app's newest log file
#   tools/mac-ios.sh signing                   create or refresh certificates and profiles (tools/AppleSigning.cs)
#   tools/mac-ios.sh device [Debug|Release]    build, install and launch on the iPhone or iPad paired with the Mac
#   tools/mac-ios.sh testflight                build the App Store .ipa and upload it to TestFlight
#
# Needs an ssh host "mac-studio" (key login) with Xcode and the .NET SDK + ios workload in ~/.dotnet that match
# (Xcode 27.2 ↔ SDK 10.0.404, ios workload 27.2.10000). MAC_HOST and MAC_DIR override the defaults.
# Signing reads the App Store Connect API key's ids from ~/.appstoreconnect/rostercontrol.env on the Mac (ASC_KEY_ID,
# ASC_ISSUER_ID, APPLE_TEAM_ID) and the key from ~/.appstoreconnect/private_keys; neither is in the repo.
set -euo pipefail

HOST="${MAC_HOST:-mac-studio}"
DIR="${MAC_DIR:-src/roster-control}"
BUNDLE="com.tylersbreton.rostercontrol"
ROOT="$(cd "$(dirname "$0")/.." && pwd)"

remote() {
    ssh -o BatchMode=yes "$HOST" "export DOTNET_ROOT=\$HOME/.dotnet PATH=\$HOME/.dotnet:\$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1 MSBUILDDISABLENODEREUSE=1; [ -f ~/.appstoreconnect/rostercontrol.env ] && . ~/.appstoreconnect/rostercontrol.env; cd \"$DIR\" && $*"
}

# Loads what `signing` set up and unlocks its keychain (single-quoted: expands on the Mac). Build servers left by an
# earlier ssh session can't use the keychain once that session ends (codesign: errSecInternalComponent), so they're
# shut down first (and remote() turns MSBuild node reuse off).
SIGNED='dotnet build-server shutdown >/dev/null 2>&1; { [ -f ~/.appstoreconnect/rostercontrol/signing.env ] || { echo "Run tools/mac-ios.sh signing first."; exit 1; }; } && . ~/.appstoreconnect/rostercontrol/signing.env && security unlock-keychain -p "$(cat "$SIGNING_KEYCHAIN_PASSWORD_FILE")" "$SIGNING_KEYCHAIN"'

# The first physical iPhone or iPad paired with the Mac.
phone_id() {
    ssh -o BatchMode=yes "$HOST" "xcrun devicectl list devices 2>/dev/null" | grep -F "physical" \
        | grep -oE "[0-9A-F]{8}-[0-9A-F]{16}|[0-9A-F]{8}-([0-9A-F]{4}-){3}[0-9A-F]{12}" | head -1 || true
}

device_id() {
    local name="${1:-iPhone Duo}"
    ssh -o BatchMode=yes "$HOST" "xcrun simctl list devices available" | grep -F "    $name (" | head -1 | sed -E 's/.*\(([0-9A-F-]{36})\).*/\1/'
}

sync() {
    ssh -o BatchMode=yes "$HOST" "mkdir -p \"$DIR\""
    (cd "$ROOT" && git ls-files -co --exclude-standard -z | tar --null -T - -cf -) | ssh -o BatchMode=yes "$HOST" "tar -xf - -C \"$DIR\""
    echo "Synced to $HOST:$DIR"
}

build() {
    sync
    # Synced files keep their Windows times, which can look older than the last build: always regenerate Info.plist.
    remote "rm -f src/RosterControl.iOS/obj/Debug/net10.0-ios/iossimulator-arm64/AppManifest.plist; dotnet build src/RosterControl.iOS -c Debug -r iossimulator-arm64 -nologo -v quiet"
}

app_path() {
    remote "ls -d src/RosterControl.iOS/bin/Debug/net10.0-ios/iossimulator-arm64/RosterControl.app" | tail -1
}

run() {
    local name="${1:-iPhone Duo}" id
    build
    id="$(device_id "$name")"
    [ -n "$id" ] || { echo "No simulator named '$name'"; exit 1; }
    ssh -o BatchMode=yes "$HOST" "xcrun simctl boot $id 2>/dev/null || true; xcrun simctl bootstatus $id -b >/dev/null"
    remote "xcrun simctl install $id \"\$(pwd)/$(app_path)\" && xcrun simctl terminate $id $BUNDLE 2>/dev/null; xcrun simctl launch $id $BUNDLE"
    echo "Launched on $name ($id)"
}

# Devices with two screens (iPhone Duo) save one file per screen: <out>-display<N>.png.
shot() {
    local out="$1" name="${2:-iPhone Duo}" id displays d
    id="$(device_id "$name")"
    displays="$(ssh -o BatchMode=yes "$HOST" "xcrun simctl io $id screenshot --type=png /tmp/rc-shot.png 2>&1 >/dev/null | sed -nE 's/.*--display=([0-9]+).*/\1/p'")"
    if [ -z "$displays" ]; then
        ssh -o BatchMode=yes "$HOST" "cat /tmp/rc-shot.png" > "$out"
        echo "Saved $out"
        return
    fi
    for d in $displays; do
        ssh -o BatchMode=yes "$HOST" "xcrun simctl io $id screenshot --display=$d --type=png /tmp/rc-shot.png >/dev/null 2>&1 && cat /tmp/rc-shot.png" > "${out%.png}-display$d.png"
        echo "Saved ${out%.png}-display$d.png"
    done
}

log() {
    local name="${1:-iPhone Duo}" id
    id="$(device_id "$name")"
    ssh -o BatchMode=yes "$HOST" "d=\$(xcrun simctl get_app_container $id $BUNDLE data) && f=\$(ls -t \"\$d/Library/Application Support/RosterControl/logs/\"*.log | head -1) && cat \"\$f\""
}

signing() {
    sync
    remote "dotnet run tools/AppleSigning.cs"
}

# Debug (the default) builds quicker; Release is what TestFlight gets (trimmed), here signed for the device instead.
device() {
    local config="${1:-Debug}" id
    id="$(phone_id)"
    [ -n "$id" ] || { echo "No iPhone or iPad is paired with $HOST (plug it in, unlock it and trust the Mac)."; exit 1; }
    sync
    remote "$SIGNED && rm -f src/RosterControl.iOS/obj/$config/net10.0-ios/ios-arm64/AppManifest.plist && dotnet build src/RosterControl.iOS -c $config -r ios-arm64 -nologo -v quiet -p:CodesignKey=\"\$DEV_IDENTITY\" -p:CodesignProvision=\"\$DEV_PROFILE\" -p:CodesignKeychain=\"\$SIGNING_KEYCHAIN\""
    remote "xcrun devicectl device install app --device $id src/RosterControl.iOS/bin/$config/net10.0-ios/ios-arm64/RosterControl.app && xcrun devicectl device process launch --terminate-existing --device $id $BUNDLE"
    echo "Launched on the device ($config)"
}

# The build number is the UTC date and time (each upload needs a higher one); the version is the app's (Directory.Build.props).
testflight() {
    local build ipa=src/RosterControl.iOS/bin/Release/net10.0-ios/ios-arm64/publish/RosterControl.ipa
    build="$(date -u +%y%m%d.%H%M)"
    sync
    remote "$SIGNED && rm -rf src/RosterControl.iOS/obj/Release/net10.0-ios/ios-arm64/AppManifest.plist src/RosterControl.iOS/bin/Release/net10.0-ios/ios-arm64/publish && dotnet publish src/RosterControl.iOS -c Release -r ios-arm64 -nologo -v quiet -p:ApplicationVersion=$build -p:CodesignKey=\"\$DIST_IDENTITY\" -p:CodesignProvision=\"\$DIST_PROFILE\" -p:CodesignKeychain=\"\$SIGNING_KEYCHAIN\""
    remote "xcrun altool --upload-app -f $ipa -t ios --apiKey \"\$ASC_KEY_ID\" --apiIssuer \"\$ASC_ISSUER_ID\""
    echo "Uploaded build $build. App Store Connect emails when it's processed (usually 5–30 minutes); then it's in TestFlight."
}

case "${1:-}" in
    sync) sync ;;
    build) build ;;
    run) run "${2:-iPhone Duo}" ;;
    shot) shot "${2:?output file}" "${3:-iPhone Duo}" ;;
    log) log "${2:-iPhone Duo}" ;;
    signing) signing ;;
    device) device "${2:-Debug}" ;;
    testflight) testflight ;;
    *) sed -n '2,18p' "$0"; exit 1 ;;
esac
