import XCTest
@testable import Coral

/// Track details' text for a track's key, BPM and mood (task 321).
final class TrackAnalysisTests: XCTestCase {
    private func track(key: Components.Schemas.TrackKeyDto? = nil, bpm: Double? = nil, bpmSource: Components.Schemas.BpmSource? = nil,
                       mood: Components.Schemas.TrackMoodDto? = nil, valence: Float? = nil, energy: Float? = nil) -> Track {
        Track(id: "t1", title: "Track", durationInSeconds: 300, trackNumber: 1, discNumber: 1, sortIndex: 0,
              album: .init(id: "a1", name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000),
              key: key, mood: mood, bpm: bpm, bpmSource: bpmSource, valence: valence, energy: energy)
    }

    func testKeyShowsBothNotationsCamelotFirst() {
        XCTAssertEqual(track(key: .init(camelot: "8A", name: "A minor", source: .tag)).keyDetail(.camelot), "8A · A minor")
    }

    func testEstimatedKeyIsMarked() {
        let t = track(key: .init(camelot: "3B", name: "Db major", source: .estimated))
        XCTAssertEqual(t.keyDetail(.camelot), "≈ 3B · Db major")
        XCTAssertTrue(t.keyEstimated)
    }

    func testBpmIsRoundedAndEstimatedIsMarked() {
        XCTAssertEqual(track(bpm: 174, bpmSource: .tag).bpmDetail, "174")
        XCTAssertEqual(track(bpm: 172.4, bpmSource: .estimated).bpmDetail, "≈ 172")
        XCTAssertEqual(track(bpm: 127.5).bpmDetail, "128")
    }

    func testZeroBpmIsUnknown() {
        XCTAssertEqual(track(bpm: 0, bpmSource: .tag).bpmDetail, "Unknown")
        XCTAssertNil(track(bpm: 0).roundedBpm)
    }

    func testTrackWithoutAnalysis() {
        let t = track()
        XCTAssertEqual(t.keyDetail(.camelot), "Unknown")
        XCTAssertEqual(t.bpmDetail, "Unknown")
        XCTAssertFalse(t.keyEstimated)
        XCTAssertFalse(t.bpmEstimated)
        XCTAssertTrue(t.moodScores.isEmpty)
    }

    func testMoodScoresAsPercents() {
        let t = track(mood: .init(aggressive: 0.12, relaxed: 0.684, happy: 0.426), valence: 5.4, energy: 6.1)
        XCTAssertEqual(t.moodScores, [
            MoodScore(label: "Aggressive", percent: 12), MoodScore(label: "Relaxed", percent: 68),
            MoodScore(label: "Happy", percent: 43), MoodScore(label: "Valence", percent: 55), MoodScore(label: "Energy", percent: 64),
        ])
    }

    func testValenceWithoutMoodGivesOneRow() {
        XCTAssertEqual(track(valence: 9).moodScores, [MoodScore(label: "Valence", percent: 100)])
    }

    func testMoodWithoutValenceAndEnergy() {
        XCTAssertEqual(track(mood: .init(aggressive: 0, relaxed: 1, happy: 0.5)).moodScores.map(\.label), ["Aggressive", "Relaxed", "Happy"])
    }

    func testScalePercent() {
        XCTAssertEqual(Track.scalePercent(1), 0)
        XCTAssertEqual(Track.scalePercent(5), 50)
        XCTAssertEqual(Track.scalePercent(9), 100)
        XCTAssertEqual(Track.scalePercent(0), 0)
        XCTAssertEqual(Track.scalePercent(12), 100)
    }

    /// A track saved before the API sent these fields still decodes, with no analysis.
    func testOldSavedTrackDecodes() throws {
        let json = #"{"id":"t1","title":"Old","durationInSeconds":300,"trackNumber":1,"discNumber":1,"sortIndex":0,"#
            + #""album":{"id":"a1","name":"Album"},"artists":[],"genres":[],"favorited":false,"format":{"sampleRate":44100,"bitrate":1000}}"#
        let t = try JSONDecoder().decode(Track.self, from: Data(json.utf8))
        XCTAssertEqual(t.bpmDetail, "Unknown")
        XCTAssertTrue(t.moodScores.isEmpty)
    }
}
