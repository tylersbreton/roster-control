import SwiftUI
import WidgetKit

// Renders the widgets' views to PNGs at the system's sizes, from a snapshot the app wrote (the UI test
// Home_screen_widgets_get_today_and_the_goals saves one to artifacts/widgets/home.json): the README's and the review's
// pictures, without adding widgets to a simulator's Home Screen by hand. tools/widgets/render-ios.sh builds and runs it.
//
//   Render <home.json> <output folder> [light|dark]

@main
struct Render {
    @MainActor
    static func main() {
        let args = CommandLine.arguments
        guard args.count >= 3, let data = FileManager.default.contents(atPath: args[1]), let snapshot = HomeSnapshot.decode(data) else {
            print("Usage: Render <home.json> <output folder> [light|dark]"); exit(1)
        }
        let out = URL(fileURLWithPath: args[2])
        let scheme: ColorScheme = args.count > 3 && args[3] == "dark" ? .dark : .light
        try? FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)
        let entry = SnapshotEntry(date: Date(), snapshot: snapshot)
        // An iPhone 17 Pro's sizes (points).
        let small = CGSize(width: 170, height: 170), medium = CGSize(width: 364, height: 170), large = CGSize(width: 364, height: 382)
        let rect = CGSize(width: 172, height: 76), circle = CGSize(width: 76, height: 76)
        save(home(TodayView(entry: entry, preview: .systemSmall), small, scheme), out, "today-small", scheme)
        save(home(TodayView(entry: entry, preview: .systemMedium), medium, scheme), out, "today-medium", scheme)
        save(home(GoalsView(entry: entry, preview: .systemSmall), small, scheme), out, "goals-small", scheme)
        save(home(GoalsView(entry: entry, preview: .systemMedium), medium, scheme), out, "goals-medium", scheme)
        save(home(GoalsView(entry: entry, preview: .systemLarge), large, scheme), out, "goals-large", scheme)
        save(lock(TodayView(entry: entry, preview: .accessoryRectangular), rect), out, "today-lock-rectangular", .dark)
        save(lock(TodayView(entry: entry, preview: .accessoryCircular), circle, round: true), out, "today-lock-circular", .dark)
        save(lock(GoalsView(entry: entry, preview: .accessoryRectangular), rect), out, "goals-lock-rectangular", .dark)
        save(lock(GoalsView(entry: entry, preview: .accessoryCircular), circle, round: true), out, "goals-lock-circular", .dark)
    }

    /// A Home Screen widget: its card with the system's padding and corners.
    static func home<V: View>(_ view: V, _ size: CGSize, _ scheme: ColorScheme) -> some View {
        view.padding(16).frame(width: size.width, height: size.height)
            .background(Color.widgetCard).clipShape(RoundedRectangle(cornerRadius: 22, style: .continuous))
            .environment(\.colorScheme, scheme)
    }

    /// A Lock Screen widget: white on the wallpaper (here a dark gradient), as the system tints them.
    static func lock<V: View>(_ view: V, _ size: CGSize, round: Bool = false) -> some View {
        view.frame(width: size.width, height: size.height)
            .background(round ? AnyView(Circle().fill(.white.opacity(0.18))) : AnyView(Color.clear))
            .foregroundStyle(.white).tint(.white)
            .environment(\.colorScheme, .dark)
    }

    @MainActor
    static func save<V: View>(_ view: V, _ out: URL, _ name: String, _ scheme: ColorScheme) {
        // On a backdrop (the Home Screen's wallpaper), with room around the widget.
        let framed = view.padding(24).background(
            LinearGradient(colors: scheme == .dark ? [Color(red: 0.1, green: 0.12, blue: 0.2), Color(red: 0.22, green: 0.14, blue: 0.3)]
                                                   : [Color(red: 0.62, green: 0.75, blue: 0.93), Color(red: 0.86, green: 0.74, blue: 0.9)],
                           startPoint: .topLeading, endPoint: .bottomTrailing))
        let renderer = ImageRenderer(content: framed)
        renderer.scale = 3
        guard let png = renderer.uiImage?.pngData() else { print("Couldn't render \(name)"); return }
        let file = out.appendingPathComponent("\(name)-\(scheme == .dark ? "dark" : "light").png")
        try? png.write(to: file)
        print("Saved \(file.path)")
    }
}
