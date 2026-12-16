#!/usr/bin/env bash
# Builds the widget extension (RosterWidgets.appex) and the app's small bridge to WidgetKit (RosterWidgetCenter.framework)
# with swiftc, for RosterControl.iOS to embed (its BuildWidgets target runs this on the Mac). No Xcode project: the Swift
# files, Info.plist and translations in Widgets/ and WidgetCenter/ are all of it.
#
#   build.sh <iphonesimulator|iphoneos> <version> <build number> <output folder> [provisioning profile]
#
# The .NET build signs the extension with the app's identity and the RosterWidgets.entitlements written here: for the
# simulator, Widgets/Entitlements.plist; for a device, the extension's own profile (copied in as embedded.mobileprovision)
# gives its app id, team and debugging permission, with the App Group.
set -euo pipefail

SDK_NAME="$1" VERSION="$2" BUILD="$3" OUT="$4" PROFILE="${5:-}"
HERE="$(cd "$(dirname "$0")" && pwd)"
SRC="$HERE/Widgets"
MIN_OS=17.0
APPEX="$OUT/RosterWidgets.appex"

SDK_PATH="$(xcrun --sdk "$SDK_NAME" --show-sdk-path)"
SDK_VERSION="$(xcrun --sdk "$SDK_NAME" --show-sdk-version)"
case "$SDK_NAME" in
    iphonesimulator) TARGET="arm64-apple-ios$MIN_OS-simulator"; PLATFORM=iPhoneSimulator ;;
    iphoneos) TARGET="arm64-apple-ios$MIN_OS"; PLATFORM=iPhoneOS ;;
    *) echo "Unknown SDK $SDK_NAME"; exit 1 ;;
esac

# Skipped when nothing changed since the last build of the same version.
STAMP="$OUT/.stamp"
SIGNATURE="$SDK_NAME $VERSION $BUILD $PROFILE $(cat "$SRC"/*.swift "$SRC"/Info.plist "$SRC"/*.lproj/* "$HERE"/WidgetCenter/*.swift "$0" | shasum | cut -d' ' -f1)"
if [ -f "$STAMP" ] && [ "$(cat "$STAMP")" = "$SIGNATURE" ] && [ -d "$APPEX" ] && [ -d "$OUT/RosterWidgetCenter.framework" ] && [ -f "$OUT/RosterWidgets.entitlements" ]; then
    echo "Widgets: up to date"
    exit 0
fi

rm -rf "$APPEX"
mkdir -p "$APPEX"
# The entry point is Foundation's NSExtensionMain, as Xcode links every app extension (App Store Connect rejects an
# extension without it: ITMS-90898); it hands over to the widget bundle's @main.
xcrun --sdk "$SDK_NAME" swiftc -target "$TARGET" -sdk "$SDK_PATH" -O -parse-as-library -application-extension -module-name RosterWidgets \
    -Xlinker -application_extension -Xlinker -e -Xlinker _NSExtensionMain "$SRC"/*.swift -o "$APPEX/RosterWidgets"

# Info.plist with the app's version, and what Xcode would add about the SDK (App Store Connect checks them).
sed -e "s/\$(VERSION)/$VERSION/" -e "s/\$(BUILD)/$BUILD/" "$SRC/Info.plist" > "$APPEX/Info.plist"
P=/usr/libexec/PlistBuddy
$P -c "Add :CFBundleSupportedPlatforms array" -c "Add :CFBundleSupportedPlatforms:0 string $PLATFORM" \
   -c "Add :DTPlatformName string $SDK_NAME" -c "Add :DTPlatformVersion string $SDK_VERSION" \
   -c "Add :DTSDKName string $SDK_NAME$SDK_VERSION" -c "Add :DTPlatformBuild string $(xcrun --sdk "$SDK_NAME" --show-sdk-build-version)" \
   -c "Add :DTXcode string $(xcodebuild -version | awk '/Xcode/{split($2,v,"."); printf "%d%d%d0", v[1], v[2], v[3]}')" \
   -c "Add :DTXcodeBuild string $(xcodebuild -version | awk '/Build version/{print $3}')" \
   -c "Add :DTCompiler string com.apple.compilers.llvm.clang.1_0" "$APPEX/Info.plist"
plutil -convert binary1 "$APPEX/Info.plist"

for lproj in "$SRC"/*.lproj; do
    mkdir -p "$APPEX/$(basename "$lproj")"
    plutil -convert binary1 -o "$APPEX/$(basename "$lproj")/Localizable.strings" "$lproj/Localizable.strings"
done
ENTITLEMENTS="$OUT/RosterWidgets.entitlements"
if [ -n "$PROFILE" ]; then
    cp "$PROFILE" "$APPEX/embedded.mobileprovision"
    DECODED="$OUT/profile.plist"
    security cms -D -i "$PROFILE" > "$DECODED"
    read_key() { $P -c "Print :Entitlements:$1" "$DECODED"; }
    cp "$SRC/Entitlements.plist" "$ENTITLEMENTS"
    $P -c "Add :application-identifier string $(read_key application-identifier)" \
       -c "Add :com.apple.developer.team-identifier string $(read_key com.apple.developer.team-identifier)" \
       -c "Add :get-task-allow bool $(read_key get-task-allow)" "$ENTITLEMENTS"
    rm -f "$DECODED"
else
    cp "$SRC/Entitlements.plist" "$ENTITLEMENTS"
fi

# The bridge: a framework (iOS 15, as the app) with rc_widgets_reload().
FW="$OUT/RosterWidgetCenter.framework"
rm -rf "$FW"
mkdir -p "$FW"
xcrun --sdk "$SDK_NAME" swiftc -target "${TARGET/$MIN_OS/15.0}" -sdk "$SDK_PATH" -O -parse-as-library -emit-library -module-name RosterWidgetCenter \
    -Xlinker -install_name -Xlinker @rpath/RosterWidgetCenter.framework/RosterWidgetCenter "$HERE"/WidgetCenter/*.swift -o "$FW/RosterWidgetCenter"
cat > "$FW/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
	<key>CFBundleExecutable</key><string>RosterWidgetCenter</string>
	<key>CFBundleIdentifier</key><string>com.tylersbreton.rostercontrol.widgetcenter</string>
	<key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
	<key>CFBundleName</key><string>RosterWidgetCenter</string>
	<key>CFBundlePackageType</key><string>FMWK</string>
	<key>CFBundleShortVersionString</key><string>$VERSION</string>
	<key>CFBundleVersion</key><string>$BUILD</string>
	<key>MinimumOSVersion</key><string>15.0</string>
	<key>CFBundleSupportedPlatforms</key><array><string>$PLATFORM</string></array>
</dict>
</plist>
PLIST
plutil -convert binary1 "$FW/Info.plist"

echo "$SIGNATURE" > "$STAMP"
echo "Widgets: built $APPEX"
