import XCTest
@testable import Coral

/// Labels, genres, years and compilations made from the album list.
@MainActor
final class LibraryFacetsTests: XCTestCase {
    nonisolated static func album(_ id: String, date: String? = nil, year: Int32 = 0, label: String? = nil, genres: [String]? = [],
                                  type: AlbumType = .album, artists: Int = 1) -> Album {
        var a = Album(id: id, name: id, artists: (0..<artists).map { .init(id: "a\($0)", name: "Artist \($0)", favorited: false) }, _type: type,
                      releaseYear: year, releaseDate: date, createdAt: Date(timeIntervalSince1970: 0), favorited: false)
        a.label = label.map { .init(id: $0, name: "Label \($0)") }
        a.genres = genres?.map { .init(id: $0, name: "Genre \($0)") }
        return a
    }

    private func build(_ albums: [Album]) -> LibraryFacets.Lists { LibraryFacets.build(albums, thisYear: 2026) }

    func testTheYearIsTheDatesElseReleaseYear() {
        XCTAssertEqual(Self.album("x", date: "2019-02", year: 2020).listedYear(2026), 2019)
        XCTAssertEqual(Self.album("x", year: 1957).listedYear(2026), 1957)
        XCTAssertEqual(Self.album("x", year: 2027).listedYear(2026), 2027)
        XCTAssertNil(Self.album("x", year: 2028).listedYear(2026))
        XCTAssertNil(Self.album("x", date: "2935").listedYear(2026))
        XCTAssertNil(Self.album("x").listedYear(2026))
    }

    func testALabelsReleasesFollowTheServersOrder() {
        let l = build([
            Self.album("bad", date: "2935", label: "h"), Self.album("year", date: "2020", label: "h"), Self.album("day2", date: "2020-05-14", label: "h"),
            Self.album("month", date: "2020-05", label: "h"), Self.album("day1", date: "2020-05-13", label: "h"), Self.album("old", date: "2007", label: "h"),
            Self.album("B", date: "2020-05-14", label: "h"),
        ])
        let label = l.group(.label("h"), name: "")!
        XCTAssertEqual(label.albums.map(\.id), ["B", "day2", "day1", "month", "year", "old", "bad"])
        XCTAssertEqual(label.newest.flatMap(\.albums).map(\.id), label.albums.map(\.id))
        XCTAssertEqual(label.newest.map(\.title), ["2020", "2007", "No year"])
        XCTAssertEqual(label.oldest.map(\.title), ["2007", "2020", "No year"])
        XCTAssertEqual(label.oldest.flatMap(\.albums).map(\.id), ["old", "day1", "B", "day2", "month", "year", "bad"])
        XCTAssertEqual(l.decades.map(\.id), [2020, 2000], "2935 is no year")
    }

    func testListsAndCompilationsByTypeOnly() {
        let l = build([
            Self.album("1", label: "b", genres: ["g", "h"]), Self.album("2", label: "b", genres: ["h"]), Self.album("3", label: "a", type: .compilation),
            Self.album("4", label: "c", artists: 5),
        ])
        XCTAssertEqual(l.labels.map(\.name), ["Label b", "Label a", "Label c"], "the biggest first, then by name")
        XCTAssertEqual(l.labelsByName.map(\.name), ["Label a", "Label b", "Label c"])
        XCTAssertEqual(l.firstLabel, ["L": .label("a")])
        XCTAssertEqual(l.genres.map(\.key), [.genre("h"), .genre("g")])
        XCTAssertEqual(l.group(.compilations, name: "")?.albums.map(\.id), ["3"])
        XCTAssertEqual(l.group(.label("gone"), name: "Label b")?.key, .label("b"), "a label with a new id is found by its name")
        XCTAssertNil(l.group(.label("gone"), name: "gone"))
        XCTAssertTrue(l.canPlay)
    }

    func testAnOlderServerHasNoGenresAndNoPlay() {
        let l = build([Self.album("1", year: 1999, genres: nil), Self.album("2", genres: nil, type: .compilation)])
        XCTAssertTrue(l.labels.isEmpty && l.genres.isEmpty)
        XCTAssertFalse(l.canPlay)
        XCTAssertEqual(l.decades.first?.years.map(\.name), ["1999"])
        XCTAssertNotNil(l.group(.compilations, name: ""))
    }

    func testLabelsOnThePhoneLeadTheShelf() async {
        let facets = LibraryFacets()
        facets.update(albums: [Self.album("1", label: "a"), Self.album("2", label: "a"), Self.album("3", label: "b", genres: ["g"])])
        await facets.building?.value
        XCTAssertEqual(facets.shelf(downloaded: nil).map(\.key), [.label("a"), .label("b")])
        XCTAssertEqual(facets.shelf(downloaded: ["3"]).map(\.key), [.label("b"), .label("a")])
        XCTAssertEqual(facets.onPhone(["3"]), [.label("b"), .genre("g")])
        XCTAssertEqual(facets.onPhone([]), [], "a removed download is forgotten")
    }

    /// 5,000 albums and 960 labels: the time of the build, which runs off the main thread.
    func testALargeLibrary() async {
        let albums = (0..<5_000).map { i in
            Self.album("album \(i)", date: String(format: "%d-%02d-%02d", 1960 + i % 66, 1 + i % 12, 1 + i % 28), label: "\(i % 960)", genres: ["\(i % 300)", "\(i % 7)"])
        }
        let facets = LibraryFacets()
        let start = ContinuousClock.now
        facets.update(albums: albums)
        let onMain = ContinuousClock.now - start
        await facets.building?.value
        print("LibraryFacets: \(ContinuousClock.now - start) in all, \(onMain) in update")
        XCTAssertEqual(facets.lists.labels.count, 960)
        XCTAssertLessThan(onMain, .milliseconds(100), "the build ran in update")
    }

    func testTheLibraryTabRemembersItsPage() {
        defer { UserDefaults.standard.removeObject(forKey: "libraryPage") }
        let nav = Navigation()
        nav.stacks[.library]!.routes = [.labels, .group(.label("h"), "Hyperdub")]
        XCTAssertEqual(Navigation().stacks[.library]!.routes, [.labels])
        nav.stacks[.library]!.routes = [.mixes]
        XCTAssertEqual(Navigation().stacks[.library]!.routes, [.mixes])
        nav.reset()
        XCTAssertEqual(Navigation().stacks[.library]!.routes, [], "signed out: the overview")
    }

    func testLibraryPagesShowThePlayingCover() {
        let nav = Navigation()
        nav.stacks[.home]!.routes = [.labels]
        XCTAssertTrue(nav.showsPlayingCover)
        nav.stacks[.home]!.routes = [.labels, .album("x")]
        XCTAssertFalse(nav.showsPlayingCover)
        nav.stacks[.home]!.routes = []
        XCTAssertTrue(nav.showsPlayingCover)
    }
}
