import SwiftUI
import WidgetKit

// Roster Control's home-screen and Lock Screen widgets: today's games and LP, and goal progress. They show what the app
// last wrote (HomeSnapshot) and switch to "no games yet today" at midnight on their own.

#if !WIDGET_PREVIEW
@main
#endif
struct RosterWidgets: WidgetBundle {
    var body: some Widget {
        TodayWidget()
        GoalsWidget()
    }
}

// MARK: - Timeline

struct SnapshotEntry: TimelineEntry {
    let date: Date
    let snapshot: HomeSnapshot?
    /// The snapshot is from an earlier day: its games aren't today's.
    var isNewDay: Bool { snapshot.map { $0.day != HomeSnapshot.dayString(date) } ?? false }
}

struct SnapshotProvider: TimelineProvider {
    func placeholder(in context: Context) -> SnapshotEntry { SnapshotEntry(date: Date(), snapshot: .sample) }

    func getSnapshot(in context: Context, completion: @escaping (SnapshotEntry) -> Void) {
        let saved = HomeSnapshot.load()
        // The gallery shows your own numbers once the app has written them, else an example.
        completion(SnapshotEntry(date: Date(), snapshot: context.isPreview && saved?.connected != true ? .sample : saved))
    }

    func getTimeline(in context: Context, completion: @escaping (Timeline<SnapshotEntry>) -> Void) {
        let now = Date()
        let snapshot = HomeSnapshot.load()
        // Now, and again just after midnight (a new day). The app asks for a new timeline whenever it writes one.
        let midnight = Calendar.current.date(byAdding: .minute, value: 1, to: Calendar.current.startOfDay(for: now.addingTimeInterval(86_400)))!
        completion(Timeline(entries: [SnapshotEntry(date: now, snapshot: snapshot), SnapshotEntry(date: midnight, snapshot: snapshot)],
                            policy: .after(midnight.addingTimeInterval(86_400))))
    }
}

// MARK: - Colours

extension Color {
    /// The app's gold (lighter in dark mode), as on its accent.
    static let rosterAccent = Color(UIColor { $0.userInterfaceStyle == .dark
        ? UIColor(red: 0.898, green: 0.765, blue: 0.361, alpha: 1) : UIColor(red: 0.659, green: 0.455, blue: 0.102, alpha: 1) })
    static let rosterGood = Color(UIColor { $0.userInterfaceStyle == .dark
        ? UIColor(red: 0.435, green: 0.796, blue: 0.455, alpha: 1) : UIColor(red: 0.18, green: 0.545, blue: 0.31, alpha: 1) })
    static let rosterBad = Color(UIColor { $0.userInterfaceStyle == .dark
        ? UIColor(red: 0.933, green: 0.353, blue: 0.435, alpha: 1) : UIColor(red: 0.784, green: 0.227, blue: 0.29, alpha: 1) })

    static func lp(_ sign: Int) -> Color { sign > 0 ? .rosterGood : sign < 0 ? .rosterBad : .secondary }

    /// A Home Screen widget's card: white, or the system's dark grey (as Apple's own widgets).
    static let widgetCard = Color(UIColor { $0.userInterfaceStyle == .dark ? .secondarySystemBackground : .systemBackground })
}

/// The card behind a widget on the Home Screen (the system's own on the Lock Screen and in StandBy).
struct WidgetCard<Content: View>: View {
    @ViewBuilder var content: Content
    var body: some View {
        content.containerBackground(for: .widget) { Color.widgetCard }
    }
}

/// Shown before the app has written anything, or without a Riot account.
struct MessageView: View {
    let title: String
    let message: String
    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text(title).font(.caption.weight(.semibold)).foregroundStyle(Color.rosterAccent)
            Text(message).font(.footnote).foregroundStyle(.primary).fixedSize(horizontal: false, vertical: true)
            Spacer(minLength: 0)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
    }
}

// MARK: - Today's games

struct TodayWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "today", provider: SnapshotProvider()) { entry in
            TodayView(entry: entry).widgetURL(URL(string: "rostercontrol://games"))
        }
        .configurationDisplayName(String(localized: "widget_today_name"))
        .description(String(localized: "widget_today_description"))
        .supportedFamilies([.systemSmall, .systemMedium, .accessoryRectangular, .accessoryCircular, .accessoryInline])
    }
}

struct TodayView: View {
    @Environment(\.widgetFamily) private var widgetFamily
    let entry: SnapshotEntry
    /// The family to draw (tools/widgets/render-ios.sh's previews); else the system's.
    var preview: WidgetFamily? = nil
    private var family: WidgetFamily { preview ?? widgetFamily }

    var body: some View {
        switch family {
        case .accessoryInline: inline
        case .accessoryCircular: circular.containerBackground(for: .widget) { AccessoryWidgetBackground() }
        case .accessoryRectangular: rectangular.containerBackground(for: .widget) { Color.clear }
        default: WidgetCard { home }
        }
    }

    private var ready: HomeSnapshot? { entry.snapshot?.connected == true ? entry.snapshot : nil }
    private var record: String { guard let s = ready else { return "" }; return entry.isNewDay ? s.texts.noGamesRecord : s.today.record }
    private var lp: String? { entry.isNewDay ? nil : ready?.today.lp }

    @ViewBuilder private var home: some View {
        if let s = ready {
            HStack(alignment: .top, spacing: 16) {
                VStack(alignment: .leading, spacing: 2) {
                    HStack {
                        Text(s.texts.today).font(.caption.weight(.semibold)).foregroundStyle(Color.rosterAccent)
                        Spacer(minLength: 4)
                        if family == .systemSmall { Text(s.today.queue).font(.caption2).foregroundStyle(.secondary).lineLimit(1) }
                    }
                    Text(record).font(.system(.title, design: .rounded).weight(.bold)).minimumScaleFactor(0.6).lineLimit(1)
                    if let lp { Text(lp).font(.headline).foregroundStyle(Color.lp(s.today.lpSign)).lineLimit(1) }
                    Spacer(minLength: 0)
                    Text(entry.isNewDay ? s.texts.noGamesToday : s.today.games).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
                    if family == .systemSmall { Text(s.today.rank).font(.caption2).foregroundStyle(.secondary).lineLimit(1).minimumScaleFactor(0.8) }
                }
                if family == .systemMedium {
                    VStack(alignment: .leading, spacing: 4) {
                        Text(s.today.queue).font(.caption.weight(.semibold)).foregroundStyle(.secondary)
                        Text(s.today.rank).font(.subheadline.weight(.semibold)).lineLimit(2).minimumScaleFactor(0.8)
                        if let note = s.today.lpNote, !entry.isNewDay {
                            Text(note).font(.caption2).foregroundStyle(.secondary).lineLimit(3)
                        }
                        Spacer(minLength: 0)
                        if !s.account.isEmpty { Text(s.account).font(.caption2).foregroundStyle(.tertiary).lineLimit(1) }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        } else {
            MessageView(title: entry.snapshot?.texts.today ?? String(localized: "widget_today_label"),
                        message: entry.snapshot?.texts.connect ?? String(localized: "widget_open_app"))
        }
    }

    @ViewBuilder private var rectangular: some View {
        if let s = ready {
            VStack(alignment: .leading, spacing: 0) {
                Text(s.texts.today).font(.caption.weight(.semibold)).widgetAccentable()
                HStack(spacing: 6) {
                    Text(record).font(.headline)
                    if let lp { Text(lp).font(.headline) }
                }
                Text(s.today.rank).font(.caption).foregroundStyle(.secondary).lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
        } else {
            Text(String(localized: "widget_open_app")).font(.caption)
        }
    }

    @ViewBuilder private var circular: some View {
        if let s = ready {
            VStack(spacing: 0) {
                Text(entry.isNewDay ? "0-0" : "\(s.today.wins)-\(s.today.losses)").font(.headline).minimumScaleFactor(0.6)
                Text(lp?.replacingOccurrences(of: "*", with: "") ?? s.texts.today).font(.caption2).minimumScaleFactor(0.6).lineLimit(1)
            }
        } else {
            Image(systemName: "gamecontroller")
        }
    }

    @ViewBuilder private var inline: some View {
        if let s = ready {
            Text("\(s.texts.today): " + [record, lp].compactMap { $0 }.joined(separator: " · "))
        } else {
            Text(String(localized: "widget_today_name"))
        }
    }
}

// MARK: - Goals

struct GoalsWidget: Widget {
    var body: some WidgetConfiguration {
        StaticConfiguration(kind: "goals", provider: SnapshotProvider()) { entry in
            GoalsView(entry: entry).widgetURL(URL(string: "rostercontrol://rank"))
        }
        .configurationDisplayName(String(localized: "widget_goals_name"))
        .description(String(localized: "widget_goals_description"))
        .supportedFamilies([.systemSmall, .systemMedium, .systemLarge, .accessoryRectangular, .accessoryCircular])
    }
}

struct GoalsView: View {
    @Environment(\.widgetFamily) private var widgetFamily
    let entry: SnapshotEntry
    var preview: WidgetFamily? = nil
    private var family: WidgetFamily { preview ?? widgetFamily }

    private var ready: HomeSnapshot? { entry.snapshot?.connected == true ? entry.snapshot : nil }
    private var goals: [HomeSnapshot.Goal] { (ready?.goals ?? []).map { $0.on(newDay: entry.isNewDay) } }
    private var fits: Int { family == .systemLarge ? 5 : family == .systemMedium ? 2 : 1 }

    var body: some View {
        switch family {
        case .accessoryCircular: circular.containerBackground(for: .widget) { AccessoryWidgetBackground() }
        case .accessoryRectangular: rectangular.containerBackground(for: .widget) { Color.clear }
        default: WidgetCard { home }
        }
    }

    @ViewBuilder private var home: some View {
        if let s = ready {
            VStack(alignment: .leading, spacing: family == .systemSmall ? 6 : 10) {
                HStack {
                    Text(s.texts.goals).font(.caption.weight(.semibold)).foregroundStyle(Color.rosterAccent)
                    Spacer(minLength: 4)
                    if goals.count > fits {
                        Text(s.texts.moreGoals.replacingOccurrences(of: "{0}", with: "\(goals.count - fits)"))
                            .font(.caption2).foregroundStyle(.secondary)
                    }
                }
                if goals.isEmpty {
                    Text(s.texts.noGoals).font(.footnote).fixedSize(horizontal: false, vertical: true)
                } else {
                    ForEach(goals.prefix(fits)) { goal in GoalRow(goal: goal, compact: family == .systemSmall) }
                }
                Spacer(minLength: 0)
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
        } else {
            MessageView(title: entry.snapshot?.texts.goals ?? String(localized: "widget_goals_label"),
                        message: entry.snapshot?.texts.connect ?? String(localized: "widget_open_app"))
        }
    }

    @ViewBuilder private var rectangular: some View {
        if let goal = goals.first {
            VStack(alignment: .leading, spacing: 2) {
                Text(goal.title).font(.caption.weight(.semibold)).lineLimit(1).widgetAccentable()
                Gauge(value: goal.fraction) { EmptyView() }.gaugeStyle(.accessoryLinearCapacity)
                Text(goal.progress).font(.caption2).foregroundStyle(.secondary).lineLimit(1)
            }
        } else {
            Text(ready?.texts.noGoals ?? String(localized: "widget_open_app")).font(.caption)
        }
    }

    @ViewBuilder private var circular: some View {
        if let goal = goals.first {
            Gauge(value: goal.fraction) {
                Image(systemName: "target")
            } currentValueLabel: {
                if goal.reached { Image(systemName: "checkmark") } else { Text("\(Int((goal.fraction * 100).rounded()))") }
            }
            .gaugeStyle(.accessoryCircularCapacity)
        } else {
            Image(systemName: "target")
        }
    }
}

struct GoalRow: View {
    let goal: HomeSnapshot.Goal
    let compact: Bool

    var body: some View {
        VStack(alignment: .leading, spacing: 3) {
            HStack(spacing: 4) {
                Text(goal.title).font(compact ? .caption.weight(.semibold) : .subheadline.weight(.semibold))
                    .lineLimit(compact ? 3 : 1)
                if goal.reached {
                    Spacer(minLength: 0)
                    Image(systemName: "checkmark.circle.fill").font(.caption).foregroundStyle(Color.rosterGood)
                }
            }
            Bar(fraction: goal.fraction, color: goal.reached ? .rosterGood : .rosterAccent)
            Text(goal.progress).font(.caption2).foregroundStyle(.secondary).lineLimit(compact ? 3 : 1)
        }
    }
}

/// A goal's progress: a rounded track and fill.
struct Bar: View {
    let fraction: Double
    let color: Color
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(Color.secondary.opacity(0.2))
                Capsule().fill(color).frame(width: max(6, g.size.width * min(max(fraction, 0), 1)))
            }
        }
        .frame(height: 6)
    }
}
