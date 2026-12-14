#!/usr/bin/env bash
# Pictures of the iOS widgets (light and dark, Home Screen and Lock Screen), drawn by their own SwiftUI views from the
# snapshot the UI test Home_screen_widgets_get_today_and_the_goals saves (artifacts/widgets/home.json), in the Mac's
# booted simulator. Run from the repository root on Windows: bash tools/widgets/render-ios.sh → artifacts/widgets/ios/.
set -euo pipefail
HOST="${MAC_HOST:-mac-studio}"
DIR="${MAC_DIR:-src/roster-control}"
ROOT="$(cd "$(dirname "$0")/../.." && pwd)"
[ -f "$ROOT/artifacts/widgets/home.json" ] || { echo "Run the UI test Home_screen_widgets_get_today_and_the_goals first."; exit 1; }

bash "$ROOT/tools/mac-ios.sh" sync >/dev/null
scp -q "$ROOT/artifacts/widgets/home.json" "$HOST:/tmp/rc-widgets-home.json"
ssh -o BatchMode=yes "$HOST" "set -e; cd \"$DIR/src/RosterControl.iOS.Widgets\"
    SDK=\$(xcrun --sdk iphonesimulator --show-sdk-path)
    xcrun --sdk iphonesimulator swiftc -target arm64-apple-ios17.0-simulator -sdk \"\$SDK\" -O -D WIDGET_PREVIEW -parse-as-library \
        Widgets/*.swift Preview/Render.swift -o /tmp/rc-widgets-render
    rm -rf /tmp/rc-widgets && mkdir -p /tmp/rc-widgets
    xcrun simctl spawn booted /tmp/rc-widgets-render /tmp/rc-widgets-home.json /tmp/rc-widgets light
    xcrun simctl spawn booted /tmp/rc-widgets-render /tmp/rc-widgets-home.json /tmp/rc-widgets dark"
mkdir -p "$ROOT/artifacts/widgets/ios"
ssh -o BatchMode=yes "$HOST" "cd /tmp/rc-widgets && tar -cf - *.png" | tar -xf - -C "$ROOT/artifacts/widgets/ios"
ls "$ROOT/artifacts/widgets/ios"
