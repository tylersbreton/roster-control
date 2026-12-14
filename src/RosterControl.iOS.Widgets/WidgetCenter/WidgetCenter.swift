import WidgetKit

// The app's way to WidgetKit's WidgetCenter (a Swift-only API with no .NET binding): one C function, called by
// IosHomeWidgets after it writes what the widgets show.
@_cdecl("rc_widgets_reload")
public func rcWidgetsReload() {
    WidgetCenter.shared.reloadAllTimelines()
}
