import Foundation
import Observation

typealias SoundAnalysis = Components.Schemas.SoundAnalysisStatusDto

/// What Home's analysis card shows.
struct HomeAnalysisNotice: Equatable {
    /// Analysed tracks out of all tracks, 0 to 1.
    let fraction: Double
    /// "About 2 h 45 min left", or the count ("6,200 of 27,000") until the server knows the time.
    let progress: String
}

/// When Home's card for the first sound analysis shows. The same rule as Coral.Web's `lib/analysisNotice.ts` and
/// Desktop's `AnalysisNotice`.
///
/// - It appears for a first analysis: analysis runs, at least 100 tracks wait, and fewer are analysed than wait. A few
///   new tracks, or a new folder on a big library, don't bring it up.
/// - Once it appeared (the phone keeps that), it stays while tracks remain, also through the short pauses of a first
///   scan. It goes after a minute without analysis, when nothing remains (that also forgets it appeared), or when it
///   is closed, which is for good.
enum AnalysisNoticeRule {
    /// Tracks that must wait before the card appears.
    static let minWaiting = 100
    /// How long analysis may pause before the card goes.
    static let stopAfter: TimeInterval = 60

    struct Result: Equatable {
        let show: Bool
        /// The "appeared" flag the phone keeps from now on.
        let shown: Bool
    }

    static func decide(analysing: Bool, analysed: Int, remaining: Int, total: Int, shown: Bool, closed: Bool,
                       idleFor: TimeInterval) -> Result {
        if remaining <= 0 || total <= 0 { return Result(show: false, shown: false) }
        let first = analysing && remaining >= minWaiting && analysed < remaining
        let kept = shown || first
        return Result(show: kept && !closed && idleFor < stopAfter, shown: kept)
    }

    /// The card's line after "Coral is finding music that sounds alike · ".
    static func progress(analysed: Int, total: Int, secondsLeft: Int?, locale: Locale = .current) -> String {
        if let s = secondsLeft, s > 0 { return "About \(durationText(s)) left" }
        return "\(analysed.formatted(.number.locale(locale))) of \(total.formatted(.number.locale(locale)))"
    }
}

/// Home's analysis card (admins): reads the server's sound analysis status while Home is on screen, and keeps the
/// "shown" and "closed" flags per server in UserDefaults. Part of `AppModel`.
@MainActor @Observable
final class AnalysisNotice {
    /// The card, or nil when it doesn't show. Worked out when a status comes in, so views only read it.
    private(set) var notice: HomeAnalysisNotice?

    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored private let defaults: UserDefaults
    @ObservationIgnored private let now: () -> Date
    @ObservationIgnored private let sleep: @Sendable (Duration) async -> Void
    /// When the status first said `analysing: false` in a row; nil while it analyses.
    @ObservationIgnored private var idleSince: Date?
    @ObservationIgnored private var last: SoundAnalysis?
    /// The server the flags and the last status belong to.
    @ObservationIgnored private var lastServer = ""

    static let every: Duration = .seconds(10)
    static let idleEvery: Duration = .seconds(60)

    init(defaults: UserDefaults = .standard, now: @escaping () -> Date = Date.init,
         sleep: @escaping @Sendable (Duration) async -> Void = { try? await Task.sleep(for: $0) }) {
        self.defaults = defaults
        self.now = now
        self.sleep = sleep
    }

    private func key(_ name: String, _ server: String) -> String { "analysisNotice\(name).\(server)" }
    func closed(server: String) -> Bool { defaults.bool(forKey: key("Closed", server)) }

    /// Reads the status now, then every 10 s while tracks wait or analysis runs, and every minute while idle (nothing
    /// waits): the phone hears of no scan or analysis that starts elsewhere. Run it from a view's `.task`, so it stops
    /// when Home is off screen or the app is in the background.
    func watch() async {
        while !Task.isCancelled {
            // Not an admin (or not yet known), or signed out: no card.
            guard let app, app.role == .admin, let api = app.api else { notice = nil; return }
            let server = app.server
            // Another server's card never shows here, also before the first read.
            if server != lastServer { notice = nil }
            guard !closed(server: server) else { notice = nil; return }
            do {
                let s = try await api.run { try await $0.getSoundAnalysis().ok.body.json }
                guard !Task.isCancelled, app.server == server else { return }
                apply(s, server: server)
            } catch {
                // A failed read changes nothing on screen; the next one tries again.
                Log.network.info("sound analysis status: \(error.localizedDescription, privacy: .public)")
            }
            let busy = last.map { $0.analysing || $0.remainingTracks > 0 } ?? false
            await sleep(busy ? Self.every : Self.idleEvery)
        }
    }

    /// Takes a status: updates the flags and the card.
    func apply(_ s: SoundAnalysis, server: String) {
        if server != lastServer { idleSince = nil; lastServer = server }
        last = s
        if s.analysing { idleSince = nil } else if idleSince == nil { idleSince = now() }
        let shownKey = key("Shown", server)
        let r = AnalysisNoticeRule.decide(analysing: s.analysing, analysed: Int(s.analysedTracks), remaining: Int(s.remainingTracks),
                                          total: Int(s.totalTracks), shown: defaults.bool(forKey: shownKey),
                                          closed: closed(server: server), idleFor: idleSince.map { now().timeIntervalSince($0) } ?? 0)
        if r.shown != defaults.bool(forKey: shownKey) { defaults.set(r.shown, forKey: shownKey) }
        let next = r.show ? HomeAnalysisNotice(
            fraction: s.totalTracks > 0 ? Double(s.analysedTracks) / Double(s.totalTracks) : 0,
            progress: AnalysisNoticeRule.progress(analysed: Int(s.analysedTracks), total: Int(s.totalTracks),
                                                  secondsLeft: s.secondsLeft.map(Int.init))) : nil
        if next != notice { notice = next }
    }

    /// Sign-out: forgets the card and the last status. The flags stay on the phone, per server.
    func reset() {
        notice = nil
        last = nil
        idleSince = nil
        lastServer = ""
    }

    /// Hide: closes the card for good on this phone, for this server.
    func hide(server: String) {
        defaults.set(true, forKey: key("Closed", server))
        notice = nil
    }

    #if DEBUG
    func design(_ n: HomeAnalysisNotice?) { notice = n }
    #endif
}
