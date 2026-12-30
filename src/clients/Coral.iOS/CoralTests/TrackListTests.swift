import XCTest
@testable import Coral

/// The Tracks page's list: the server's pages joined with their letter groups, and the downloaded tracks sorted and
/// searched on the phone in the server's order.
final class TrackListTests: XCTestCase {
    static func track(_ id: String, _ title: String, artists: [String] = ["Burial"], album: String = "Album", seconds: Int32 = 200) -> Track {
        Track(id: id, title: title, durationInSeconds: seconds, trackNumber: 1, discNumber: 1, sortIndex: 0,
              album: .init(id: "al-\(album)", name: album),
              artists: artists.map { .init(id: "ar-\($0)", name: $0, favorited: false, role: .main) }, genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private func letters(_ list: TrackList) -> [String] { list.groups.map { "\($0.letter ?? "none")\($0.range.count)" } }

    func testPagesJoinInOrderAndGroupsGoOnAcrossThem() {
        var list = TrackList(query: .init(), page: [Self.track("1", "!!!"), Self.track("2", "Archangel")], total: 5)
        XCTAssertTrue(list.hasMore)
        XCTAssertEqual(letters(list), ["#1", "A1"])
        list.append([Self.track("3", "Aquemini"), Self.track("4", "Burn")], total: 5)
        XCTAssertEqual(list.tracks.map(\.id), ["1", "2", "3", "4"])
        XCTAssertEqual(letters(list), ["#1", "A2", "B1"])
        list.append([Self.track("5", "山")], total: 5)
        // Other scripts come at the end, under a second #, with an id of its own.
        XCTAssertEqual(letters(list), ["#1", "A2", "B1", "#1"])
        XCTAssertEqual(Set(list.groups.map(\.id)).count, 4)
        XCTAssertFalse(list.hasMore)
        XCTAssertEqual(list.groups.flatMap { list.rows($0).map(\.index) }, [0, 1, 2, 3, 4])
        XCTAssertEqual(list.groups.flatMap { list.rows($0).map(\.id) }, ["1", "2", "3", "4", "5"])
    }

    /// A scan between two pages moves rows: a track that comes again is one row, and the next page starts after the rows that came.
    func testATrackThatComesAgainIsOneRow() {
        var list = TrackList(query: .init(), page: [Self.track("1", "A"), Self.track("2", "B")], total: 4)
        list.append([Self.track("2", "B"), Self.track("3", "C")], total: 5)
        XCTAssertEqual(list.tracks.map(\.id), ["1", "2", "3"])
        XCTAssertEqual(list.fetched, 4)
        XCTAssertEqual(list.total, 5)
        XCTAssertTrue(list.hasMore)
        // An empty page ends the list.
        list.append([], total: 5)
        XCTAssertFalse(list.hasMore)
    }

    func testLetters() {
        for (name, letter) in [("Émilie", "E"), ("aquemini", "A"), ("Østen", "O"), ("Łódź", "L"), ("Æon", "A"), ("Ｂurial", "B"),
                               ("2Pac", "#"), ("", "#"), ("“Heroes”", "#"), ("山下達郎", "#"), ("Жар", "#")] {
            XCTAssertEqual(TrackList.letter(name), letter, name)
        }
    }

    static let downloads = [
        track("1", "Untrue", album: "Untrue"), track("2", "Track 10", artists: ["A"]), track("3", "Track 2", artists: ["A"]),
        track("4", "2 Of Amerikaz Most Wanted", artists: ["2Pac", "Snoop Dogg"]), track("5", "émilie", artists: ["Calibre"]),
        track("6", "Archangel", album: "Untrue"), track("7", "キスカ", artists: ["山下達郎"]),
    ]

    func testDownloadedTracksComeInTheServersOrder() {
        let title = TrackList(downloaded: Self.downloads, query: .init())
        XCTAssertEqual(title.tracks.map(\.id), ["4", "6", "5", "3", "2", "1", "7"])
        XCTAssertEqual(letters(title), ["#1", "A1", "E1", "T2", "U1", "#1"])
        XCTAssertEqual(title.total, 7)
        XCTAssertFalse(title.hasMore)
        let artist = TrackList(downloaded: Self.downloads, query: .init(sort: "artist"))
        XCTAssertEqual(artist.tracks.map(\.id), ["4", "3", "2", "6", "1", "5", "7"])
    }

    func testRecentlyModifiedHasTheServersPlacesAndNoLetters() {
        let list = TrackList(downloaded: Self.downloads, query: .init(sort: TrackQuery.modified), places: ["7": 0, "1": 3, "6": 40, "2": 9, "5": 1])
        XCTAssertEqual(list.tracks.map(\.id), ["7", "5", "1", "2", "6", "4", "3"], "no place: last, by title")
        XCTAssertEqual(letters(list), ["none7"])
    }

    func testFindInDownloadedTracks() {
        func find(_ s: String) -> [String] { TrackList(downloaded: Self.downloads, query: .init(find: s)).tracks.map(\.id) }
        XCTAssertEqual(find(" untrue "), ["6", "1"], "the album's name counts")
        XCTAssertEqual(find("EMILIE"), ["5"])
        XCTAssertEqual(find("2pac"), ["4"])
        XCTAssertEqual(find("zzqx"), [])
    }
}
