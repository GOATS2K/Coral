@testable import Coral
import XCTest

final class MixTracklistTests: XCTestCase {
    private let list = MixTracklist(trackId: "mix", tunes: [
        MixTune(start: 0, title: "One"), MixTune(start: 100, title: "Two"),
        MixTune(start: 130, title: "Over Two", over: true), MixTune(start: 200),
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

    @MainActor func testAConfirmedMaybeStaysConfirmed() {
        let mix = MixPlayback()
        let tune = MixTune(start: 0, title: "One", maybe: true)
        mix.tracklists["m"] = MixTracklist(trackId: "m", tunes: [tune])
        mix.follow("m", at: 1)
        XCTAssertEqual(mix.tunes.first?.maybe, true)
        mix.confirm(tune.id)
        mix.follow("m", at: 2)
        XCTAssertEqual(mix.tunes.first?.maybe, false)
    }

    func testLinesKeepADoubleTogether() {
        XCTAssertEqual(list.lines.map(\.name), ["One", "Two", "Over Two", "ID - ID"])
        XCTAssertEqual(list.stepStart(before: 3), 1, "the whole double, not only its second tune")
        XCTAssertEqual(list.stepStart(before: 1), 0)
        XCTAssertEqual(list.stepStart(before: 0), 0)
    }

    @MainActor private func tune(_ start: Int, _ title: String, by artist: String, over: Bool = false, liked: Bool = false) -> MixTune {
        var track = RemoteFixture.track(1)
        track.id = "t-\(title)"; track.title = title; track.album = .init(id: "a-\(title)", name: title); track.favorited = liked
        return MixTune(start: start, track: track, artist: artist, over: over)
    }

    @MainActor func testADoubleInTheFullPlayer() {
        let mix = QueueItem(track: RemoteFixture.track(1), artwork: nil)
        let first = MixTune(start: 0, artist: "Anile", title: "First"), second = tune(10, "Second", by: "x", over: true)
        let named = MixTune(start: 10, artist: "Breakage", title: "Second", over: true)
        let s = NowShowing(first, over: [named], whole: [first, named], in: mix) { _ in nil }
        XCTAssertEqual(s.heading, "First")
        XCTAssertEqual(s.detail, "Anile · w/ Breakage – Second")
        XCTAssertEqual(s.title, "First w/ Second", "the small bars keep one line")
        XCTAssertNil(s.favourite, "the first tune isn't in the library: nothing to like")
        // The second tune's cover, already before that tune starts.
        var asked: [String] = []
        _ = NowShowing(first, whole: [first, second], in: mix) { asked.append($0); return nil }
        XCTAssertEqual(asked, ["a-Second"])
        XCTAssertEqual(list.whole(list.steps[1]).map(\.name), ["Two", "Over Two"])
        XCTAssertEqual(list.whole(list.steps[0]).map(\.name), ["One"])
    }

    @MainActor func testTheHeartIsTheTunesNotTheMixs() {
        let mix = QueueItem(track: RemoteFixture.track(1), artwork: nil)
        let liked = tune(0, "Liked", by: "x", liked: true), over = tune(5, "Over", by: "x", over: true)
        XCTAssertEqual(NowShowing(liked, over: [over], whole: [liked, over], in: mix) { _ in nil }.favourite, .init(id: "t-Liked", server: true))
        XCTAssertEqual(NowShowing(mix).favourite?.id, mix.track.id, "outside a mix the track's")
        let id = MixTune(start: 0)
        XCTAssertNil(NowShowing(id, whole: [id], in: mix) { _ in nil }.favourite)
    }

    func testATuneNobodyKnows() {
        XCTAssertEqual(list.steps.last?.name, "ID - ID")
        XCTAssertEqual(list.steps.last?.unknown, true)
    }
}
