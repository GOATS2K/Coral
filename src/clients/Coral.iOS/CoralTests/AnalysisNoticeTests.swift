import XCTest
@testable import Coral

/// Home's card for the first sound analysis: when it shows, its words, and the flags kept per server.
@MainActor
final class AnalysisNoticeTests: XCTestCase {
    private var defaults: UserDefaults!
    private var clock = Date(timeIntervalSince1970: 1_800_000_000)
    private let server = "http://saturn:5031"

    override func setUp() async throws {
        defaults = UserDefaults(suiteName: "AnalysisNoticeTests")!
        defaults.removePersistentDomain(forName: "AnalysisNoticeTests")
    }

    private func model() -> AnalysisNotice { AnalysisNotice(defaults: defaults, now: { [unowned self] in clock }) }

    private func status(analysing: Bool = true, analysed: Int, total: Int, secondsLeft: Int? = nil) -> SoundAnalysis {
        .init(totalTracks: Int32(total), analysedTracks: Int32(analysed), failedTracks: 0, remainingTracks: Int32(total - analysed),
              analysing: analysing, secondsLeft: secondsLeft.map(Int32.init), maxConcurrentInstances: 1, cpuCores: 8)
    }

    func testFirstAnalysisShowsTheCount() {
        let m = model()
        m.apply(status(analysed: 6_200, total: 27_000), server: server)
        XCTAssertEqual(m.notice?.fraction ?? 0, 6_200.0 / 27_000, accuracy: 0.0001)
        XCTAssertEqual(m.notice?.progress, AnalysisNoticeRule.progress(analysed: 6_200, total: 27_000, secondsLeft: nil))
    }

    func testTheWords() {
        let gb = Locale(identifier: "en_GB")
        XCTAssertEqual(AnalysisNoticeRule.progress(analysed: 6_200, total: 27_000, secondsLeft: nil, locale: gb), "6,200 of 27,000")
        XCTAssertEqual(AnalysisNoticeRule.progress(analysed: 1, total: 2, secondsLeft: 9_900), "About 2 h 45 min left")
        XCTAssertEqual(AnalysisNoticeRule.progress(analysed: 1, total: 2, secondsLeft: 7_200), "About 2 h left")
        XCTAssertEqual(AnalysisNoticeRule.progress(analysed: 1, total: 2, secondsLeft: 2_340), "About 39 min left")
        XCTAssertEqual(AnalysisNoticeRule.progress(analysed: 1, total: 2, secondsLeft: 24), "About 24 sec left")
    }

    func testTimeLeftFromTheServer() {
        let m = model()
        m.apply(status(analysed: 6_200, total: 27_000, secondsLeft: 9_900), server: server)
        XCTAssertEqual(m.notice?.progress, "About 2 h 45 min left")
    }

    func testAFewNewTracksDontShowIt() {
        let m = model()
        m.apply(status(analysed: 585, total: 625), server: server)   // 40 wait
        XCTAssertNil(m.notice)
    }

    func testANewFolderOnABigLibraryDoesntShowIt() {
        let m = model()
        m.apply(status(analysed: 27_000, total: 29_000), server: server)   // 2,000 wait, fewer than analysed
        XCTAssertNil(m.notice)
    }

    func testNotWhileAnalysisCantRun() {
        let m = model()
        m.apply(status(analysing: false, analysed: 0, total: 27_000), server: server)
        XCTAssertNil(m.notice)
    }

    func testOnceShownItStaysPastHalfwayAndAfterARelaunch() {
        model().apply(status(analysed: 100, total: 27_000), server: server)
        let later = model()   // a relaunch: a new model on the same defaults
        later.apply(status(analysed: 20_000, total: 27_000), server: server)
        XCTAssertNotNil(later.notice)
    }

    func testAShortPauseKeepsItAndAMinuteHidesIt() {
        let m = model()
        m.apply(status(analysed: 100, total: 27_000), server: server)
        m.apply(status(analysing: false, analysed: 150, total: 27_000), server: server)
        clock += 30
        m.apply(status(analysing: false, analysed: 150, total: 27_000), server: server)
        XCTAssertNotNil(m.notice, "a pause under a minute keeps the card")
        clock += 31
        m.apply(status(analysing: false, analysed: 150, total: 27_000), server: server)
        XCTAssertNil(m.notice, "a minute without analysis hides it")
        m.apply(status(analysed: 160, total: 27_000), server: server)
        XCTAssertNotNil(m.notice, "it comes back when analysis does")
    }

    func testDoneClearsTheShownFlag() {
        let m = model()
        m.apply(status(analysed: 100, total: 27_000), server: server)
        m.apply(status(analysing: false, analysed: 27_000, total: 27_000), server: server)
        XCTAssertNil(m.notice)
        // A later small run starts from the first rule again.
        m.apply(status(analysed: 27_000, total: 27_040), server: server)
        XCTAssertNil(m.notice)
    }

    func testHideIsForGoodOnThisServer() {
        let m = model()
        m.apply(status(analysed: 100, total: 27_000), server: server)
        m.hide(server: server)
        XCTAssertNil(m.notice)
        let later = model()
        later.apply(status(analysed: 200, total: 27_000), server: server)
        XCTAssertNil(later.notice)
        XCTAssertTrue(later.closed(server: server))
        // Another server keeps its own flags.
        later.apply(status(analysed: 200, total: 27_000), server: "http://pluto:5031")
        XCTAssertNotNil(later.notice)
    }

    func testSignOutForgetsTheCard() {
        let m = model()
        m.apply(status(analysed: 100, total: 27_000), server: server)
        m.reset()
        XCTAssertNil(m.notice)
    }

    func testWatchWithoutAnAdminClearsTheCard() async {
        let m = model()
        m.apply(status(analysed: 100, total: 27_000), server: server)
        let app = AppModel(store: nil)   // signed out, no role; `app` is weak, so keep it here
        m.app = app
        await m.watch()
        XCTAssertNil(m.notice)
    }
}
