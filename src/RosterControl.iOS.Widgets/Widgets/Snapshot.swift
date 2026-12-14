import Foundation

/// What the app writes for the widgets (RosterControl.Core.Rules.HomeWidgetSnapshot, as camelCase JSON): every text already
/// in the app's language. Kept in the App Group's container, so it never leaves the device.
struct HomeSnapshot: Codable {
    static let currentVersion = 1
    static let appGroup = "group.com.tylersbreton.rostercontrol"
    static let fileName = "widgets/home.json"

    var version: Int
    var updatedAt: Date
    var day: String
    var connected: Bool
    var account: String
    var today: Today
    var goals: [Goal]
    var texts: Texts

    struct Today: Codable {
        var wins: Int
        var losses: Int
        var record: String
        var lp: String?
        var lpSign: Int
        var lpNote: String?
        var rank: String
        var tier: String?
        var queue: String
        var games: String
    }

    struct Goal: Codable, Identifiable {
        var id: String
        var title: String
        var progress: String
        var fraction: Double
        var reached: Bool
        var kind: String
        var newDayProgress: String?
        var newDayFraction: Double?
        var newDayReached: Bool?

        /// As it shows once the snapshot's day is over (`newDay`): a daily habit starts over.
        func on(newDay: Bool) -> Goal {
            guard newDay, let progress = newDayProgress else { return self }
            var g = self
            g.progress = progress
            g.fraction = newDayFraction ?? fraction
            g.reached = newDayReached ?? reached
            return g
        }
    }

    struct Texts: Codable {
        var today: String
        var goals: String
        var noGamesToday: String
        var noGamesRecord: String
        var noGoals: String
        var connect: String
        var moreGoals: String
    }

    static func load() -> HomeSnapshot? {
        guard let folder = FileManager.default.containerURL(forSecurityApplicationGroupIdentifier: appGroup),
              let data = try? Data(contentsOf: folder.appendingPathComponent(fileName)) else { return nil }
        return decode(data)
    }

    static func decode(_ data: Data) -> HomeSnapshot? {
        let decoder = JSONDecoder()
        decoder.dateDecodingStrategy = .custom { d in
            let text = try d.singleValueContainer().decode(String.self)
            if let date = HomeSnapshot.parseDate(text) { return date }
            throw DecodingError.dataCorrupted(.init(codingPath: d.codingPath, debugDescription: "Bad date \(text)"))
        }
        guard let snapshot = try? decoder.decode(HomeSnapshot.self, from: data), snapshot.version <= currentVersion else { return nil }
        return snapshot
    }

    /// .NET writes "2026-12-13T15:42:10.1234567-05:00" (seven fraction digits, which ISO8601DateFormatter doesn't take).
    static func parseDate(_ text: String) -> Date? {
        var s = text
        if let dot = s.firstIndex(of: "."), let end = s[dot...].firstIndex(where: { $0 == "+" || $0 == "-" || $0 == "Z" }) {
            let digits = s[s.index(after: dot)..<end]
            s.replaceSubrange(s.index(after: dot)..<end, with: String(digits.prefix(3)).padding(toLength: 3, withPad: "0", startingAt: 0))
        }
        let f = ISO8601DateFormatter()
        f.formatOptions = [.withInternetDateTime, .withFractionalSeconds]
        if let d = f.date(from: s) { return d }
        f.formatOptions = [.withInternetDateTime]
        return f.date(from: s)
    }

    /// The local day as the app writes it ("2026-12-13").
    static func dayString(_ date: Date) -> String {
        let c = Calendar.current.dateComponents([.year, .month, .day], from: date)
        return String(format: "%04d-%02d-%02d", c.year ?? 0, c.month ?? 0, c.day ?? 0)
    }

    /// The widget gallery's example, when the app hasn't written anything yet.
    static var sample: HomeSnapshot {
        let today = String(localized: "widget_today_label")
        return HomeSnapshot(
            version: currentVersion, updatedAt: Date(), day: dayString(Date()), connected: true, account: "",
            today: Today(wins: 3, losses: 1, record: "3W 1L", lp: "+38 LP", lpSign: 1, lpNote: nil, rank: "Gold II, 64 LP",
                         tier: "GOLD", queue: "Solo/Duo", games: "4"),
            goals: [
                Goal(id: "1", title: "Platinum IV", progress: "136 LP", fraction: 0.62, reached: false, kind: "Rank"),
                Goal(id: "2", title: "7.0 CS/min", progress: "6.4", fraction: 0.8, reached: false, kind: "Stat"),
                Goal(id: "3", title: "55%", progress: "58%", fraction: 1, reached: true, kind: "WinRate"),
            ],
            texts: Texts(today: today, goals: String(localized: "widget_goals_label"), noGamesToday: "", noGamesRecord: "0W 0L",
                         noGoals: "", connect: String(localized: "widget_open_app"), moreGoals: "+{0}"))
    }
}
