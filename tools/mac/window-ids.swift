// Prints the window numbers of an app's normal windows, front to back, for `screencapture -l` (tools/mac-app.sh shot).
//   swift tools/mac/window-ids.swift [owner name, default "Roster"]   (matches names containing it)
import CoreGraphics

let owner = CommandLine.arguments.count > 1 ? CommandLine.arguments[1] : "Roster"
let windows = CGWindowListCopyWindowInfo([.optionOnScreenOnly, .excludeDesktopElements], kCGNullWindowID) as? [[String: Any]] ?? []
for w in windows {
    guard let name = w[kCGWindowOwnerName as String] as? String, name.contains(owner),
          (w[kCGWindowLayer as String] as? Int) == 0, let number = w[kCGWindowNumber as String] as? Int else { continue }
    let bounds = w[kCGWindowBounds as String] as? [String: Any] ?? [:]
    print(number, bounds["Width"] ?? 0, bounds["Height"] ?? 0, name)
}
