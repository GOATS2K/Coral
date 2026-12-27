@testable import Coral
import XCTest

final class MixTracklistTests: XCTestCase {
    private let list = MixTracklist(trackId: "mix", tunes: [
        MixDesign.tune(0, "One"), MixDesign.tune(100, "Two"),
        MixDesign.tune(130, "Over Two", over: true), MixDesign.tune(200),
    ])

    func testNextGoesFromTuneToTuneAndSkipsTunesPlayedOver() {
        XCTAssertEqual(list.next(from: 0)?.start, 100)
        XCTAssertEqual(list.next(from: 110)?.start, 200)
        XCTAssertNil(list.next(from: 210), "after the last tune the queue moves on")
    }

    func testPreviousRestartsTheTuneThenGoesBack() {
        XCTAssertEqual(list.previous(from: 150, restart: true)?.start, 100)
        XCTAssertEqual(list.previous(from: 102, restart: true)?.start, 0)
        XCTAssertEqual(list.previous(from: 150, restart: false)?.start, 0, "a swipe never restarts")
        XCTAssertNil(list.previous(from: 1, restart: true), "before the first tune the queue moves")
    }

    func testASeekThatLandsALittleEarlyIsTheNewTune() {
        XCTAssertEqual(list.step(at: 99.8), 1)
        XCTAssertEqual(list.next(from: 99.8)?.start, 200)
    }

    func testADoubleShowsBothFromTheSecondTunesStart() {
        XCTAssertEqual(list.tunes(at: 120).map(\.name), ["Two"])
        XCTAssertEqual(list.tunes(at: 140).map(\.name), ["Two", "Over Two"])
        XCTAssertEqual(list.next(from: 140)?.start, 200, "Next skips the whole double")
        XCTAssertEqual(list.previous(from: 140, restart: true)?.start, 100)
        XCTAssertEqual(list.tunes(at: 205).map(\.name), ["ID - ID"])
    }

    func testLinesKeepADoubleTogether() {
        XCTAssertEqual(list.lines.map(\.name), ["One", "Two", "Over Two", "ID - ID"])
        XCTAssertEqual(list.stepStart(before: 3), 1, "the whole double, not only its second tune")
        XCTAssertEqual(list.stepStart(before: 1), 0)
        XCTAssertEqual(list.stepStart(before: 0), 0)
    }

    private func tune(_ start: Int32, _ title: String, by artist: String, over: Bool = false, liked: Bool = false, cover: String? = nil) -> MixTune {
        let art = cover.map { Artwork(small: $0, medium: $0, original: $0, colors: []) }
        return MixDesign.tune(start, by: artist, track: MixDesign.track("t-\(title)", title, artwork: art, favorited: liked), over: over)
    }

    @MainActor func testADoubleInTheFullPlayer() {
        let mix = QueueItem(track: RemoteFixture.track(1), artwork: nil)
        let first = MixDesign.tune(0, "First", by: "Anile")
        let named = MixDesign.tune(10, "Second", by: "Breakage", over: true)
        let s = NowShowing(first, over: [named], whole: [first, named], in: mix)
        XCTAssertEqual(s.heading, "First")
        XCTAssertEqual(s.detail, "Anile · w/ Breakage – Second")
        XCTAssertEqual(s.title, "First w/ Second", "the small bars keep one line")
        XCTAssertNil(s.favourite, "the first tune isn't in the library: nothing to like")
        // The second tune's cover, already before that tune starts.
        XCTAssertEqual(NowShowing(first, whole: [first, tune(10, "Second", by: "x", over: true, cover: "second")], in: mix).artwork?.small, "second")
        XCTAssertEqual(list.whole(list.steps[1]).map(\.name), ["Two", "Over Two"])
        XCTAssertEqual(list.whole(list.steps[0]).map(\.name), ["One"])
    }

    @MainActor func testTheHeartIsTheTunesNotTheMixs() {
        let mix = QueueItem(track: RemoteFixture.track(1), artwork: nil)
        let liked = tune(0, "Liked", by: "x", liked: true), over = tune(5, "Over", by: "x", over: true)
        XCTAssertEqual(NowShowing(liked, over: [over], whole: [liked, over], in: mix).favourite, .init(id: "t-Liked", server: true))
        XCTAssertEqual(NowShowing(mix).favourite?.id, mix.track.id, "outside a mix the track's")
        let id = MixDesign.tune(0)
        XCTAssertNil(NowShowing(id, whole: [id], in: mix).favourite)
    }

    @MainActor func testWhichMaybeATapConfirms() {
        let mix = QueueItem(track: RemoteFixture.track(1), artwork: nil), a = MixDesign.track("a", "A"), b = MixDesign.track("b", "B")
        func confirms(_ tune: MixTune, over: [MixTune] = []) -> String? { NowShowing(tune, over: over, whole: [tune] + over, in: mix).confirms }
        let imported = MixDesign.tune(0, "One", by: "Anile", maybe: true)
        XCTAssertEqual(confirms(imported), imported.id, "an imported line: no matches")
        let single = MixDesign.tune(0, track: a, maybe: true, matches: [a])
        XCTAssertEqual(confirms(single), single.id)
        XCTAssertNil(confirms(MixDesign.tune(0, track: a, maybe: true, matches: [a, b])), "several to choose from")
        XCTAssertNil(confirms(imported, over: [single]), "two in doubt")
        XCTAssertNil(confirms(MixDesign.tune(0, "One")), "no doubt")
    }

    func testATuneNobodyKnows() {
        XCTAssertEqual(list.steps.last?.name, "ID - ID")
        XCTAssertEqual(list.steps.last?.unknown, true)
    }
}
