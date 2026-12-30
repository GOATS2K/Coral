import XCTest
@testable import Coral

/// Task 385: the Albums tab's sorts and Downloaded only are made once per change and give what the old per-render
/// code gave. A play moves its album to the front of Recently played with no sort.
@MainActor
final class AlbumOrderTests: XCTestCase {
    static func album(_ id: String, _ name: String, _ artist: String, year: Int32) -> Album {
        Album(id: id, name: name, artists: [.init(id: "ar-\(artist)", name: artist, favorited: false)],
              releaseYear: year, createdAt: Date(timeIntervalSince1970: 0), favorited: false)
    }

    /// Newest added first. Ties: same name ("Intro", "intro"), same artist and year, same year and name.
    static let albums: [Album] = [
        album("1", "Untrue", "Burial", year: 2007),
        album("2", "Intro", "Calibre", year: 2001),
        album("3", "intro", "Burial", year: 2007),
        album("4", "Pacific", "山下達郎", year: 1978),
        album("5", "Musique Concrete", "Calibre", year: 2001),
        album("6", "Aquemini", "OutKast", year: 1998),
        album("7", "Écrit", "Émile", year: 2020),
        album("8", "All Eyez On Me", "2Pac", year: 2001),
        album("9", "Burial", "burial", year: 2007),
        album("10", "Intro", "Calibre", year: 2001),
    ]

    // The code AlbumsPage.body ran on every render before task 385.
    static func old(_ all: [Album], sort: AlbumSort, played: [String: Double]) -> [Album] {
        let byName = { (a: Album, b: Album) in a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending }
        switch sort {
        case .added, .modified: return all
        case .title: return all.sorted(by: byName)
        case .artist:
            return all.sorted { a, b in
                let c = a.artistLine.localizedCaseInsensitiveCompare(b.artistLine)
                return c == .orderedSame ? a.releaseYear > b.releaseYear : c == .orderedAscending
            }
        case .year: return all.sorted { $0.releaseYear == $1.releaseYear ? byName($0, $1) : $0.releaseYear > $1.releaseYear }
        case .played:
            return all.enumerated().sorted { a, b in
                let x = played[a.element.id] ?? 0, y = played[b.element.id] ?? 0
                return x == y ? a.offset < b.offset : x > y
            }.map(\.element)
        }
    }

    /// The sorts the old code had.
    private static let sorts = AlbumSort.allCases.filter { $0 != .modified }

    private let played: [String: Double] = ["3": 100, "6": 300, "9": 100, "2": 200]

    func testSortsMatchTheOldCode() {
        let order = AlbumOrder()
        order.update(albums: Self.albums, played: played)
        for sort in Self.sorts {
            XCTAssertEqual(order.albums(sort).map(\.id), Self.old(Self.albums, sort: sort, played: played).map(\.id), "\(sort)")
        }
    }

    func testDownloadedOnlyMatchesTheOldCode() {
        let order = AlbumOrder()
        order.update(albums: Self.albums, played: played)
        let kept: Set<String> = ["2", "3", "7", "10"]
        for sort in Self.sorts {
            let old = Self.old(Self.albums.filter { kept.contains($0.id) }, sort: sort, played: played)
            XCTAssertEqual(order.albums(sort, downloaded: kept).map(\.id), old.map(\.id), "\(sort)")
        }
        XCTAssertTrue(order.albums(.title, downloaded: []).isEmpty)
    }

    /// Newest first, to the second as the web app; equal dates by title, "2" before "10"; no date: the added date.
    func testRecentlyModified() {
        func album(_ id: String, _ name: String, _ at: Double?) -> Album {
            var a = Self.album(id, name, "Burial", year: 2007)
            a.createdAt = Date(timeIntervalSince1970: 250)
            a.modifiedAt = at.map { Date(timeIntervalSince1970: $0) }
            return a
        }
        let order = AlbumOrder()
        order.update(albums: [album("old", "A", 100), album("ten", "Vol 10", 300.1), album("none", "B", nil), album("two", "vol 2", 300)], played: [:])
        XCTAssertEqual(order.albums(.modified).map(\.id), ["two", "ten", "none", "old"])
        XCTAssertEqual(order.albums(.modified, downloaded: ["old", "ten"]).map(\.id), ["ten", "old"])
    }

    /// A server from before Recently modified refuses it: a saved choice shows the default, and the menu leaves it out.
    func testAnOlderServerHasNoRecentlyModified() {
        let order = AlbumOrder()
        order.update(albums: Self.albums, played: [:])
        XCTAssertFalse(order.sorts.contains(.modified))
        XCTAssertEqual(order.usable(.modified), .added)
        XCTAssertEqual(order.usable(tracks: TrackQuery.modified), "title")
        var dated = Self.albums
        dated[0].modifiedAt = .now
        order.update(albums: dated, played: [:])
        XCTAssertEqual(order.sorts, AlbumSort.allCases)
        XCTAssertEqual(order.usable(tracks: TrackQuery.modified), TrackQuery.modified)
    }

    func testSameInputsBuildOnce() {
        let order = AlbumOrder()
        order.update(albums: Self.albums, played: played)
        _ = order.albums(.title)
        _ = order.albums(.title)
        XCTAssertEqual(order.builds, 1)
        _ = order.albums(.title, downloaded: ["1"])
        _ = order.albums(.title, downloaded: ["1"])
        XCTAssertEqual(order.builds, 2, "the filter once per downloaded set")
        _ = order.albums(.title, downloaded: ["1", "2"])
        XCTAssertEqual(order.builds, 3)
        order.update(albums: Array(Self.albums.prefix(3)), played: played)
        XCTAssertEqual(order.albums(.title).count, 3, "new albums sort again")
        XCTAssertEqual(order.builds, 4)
    }

    func testAPlayMovesItsAlbumToTheFrontWithNoSort() {
        let order = AlbumOrder()
        var times = played
        order.update(albums: Self.albums, played: times)
        _ = order.albums(.played)
        _ = order.albums(.played, downloaded: ["5", "6", "9"])
        let builds = order.builds
        var now = 1000.0
        for id in ["5", "9", "5", "1", "10", "6", "6", "3"] {
            now += 1
            times[id] = now
            let changes = order.playedChanges
            let wasFirst = order.albums(.played).first?.id == id
            order.played(id, at: now)
            XCTAssertEqual(order.albums(.played).map(\.id), Self.old(Self.albums, sort: .played, played: times).map(\.id), "after \(id)")
            XCTAssertEqual(order.playedChanges, wasFirst ? changes : changes + 1, "redraws only when the order changes")
        }
        XCTAssertEqual(order.builds, builds, "no sort")
        XCTAssertEqual(order.albums(.played, downloaded: ["5", "6", "9"]).map(\.id), ["6", "5", "9"])
        XCTAssertEqual(order.builds, builds + 1, "Downloaded only filtered again, no sort")
        // Other sorts don't move.
        XCTAssertEqual(order.albums(.title).map(\.id), Self.old(Self.albums, sort: .title, played: times).map(\.id))
    }

    func testAPlayBeforeRecentlyPlayedIsShownIsKept() {
        let order = AlbumOrder()
        order.update(albums: Self.albums, played: [:])
        order.played("7", at: 50)
        XCTAssertEqual(order.albums(.played).first?.id, "7")
    }
}
