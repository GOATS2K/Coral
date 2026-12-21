import XCTest
@testable import Coral

/// Search's chip lists load page by page. A load that was started for an older query or chip (the query changed
/// while it ran) must leave the current list alone, so that list loads its own first page.
final class SearchPageTests: XCTestCase {
    private func answer(_ names: [String], more: Bool = false) -> Components.Schemas.SearchResultPaginatedCustomData {
        let artists = names.map { ArtistRef(id: $0, name: $0, favorited: false) }
        return .init(availableRecords: more ? 1 : 0, totalRecords: Int32(names.count), resultCount: Int32(names.count),
                     data: .init(artists: artists, albums: [], tracks: [], totalArtists: Int32(names.count), totalAlbums: 0, totalTracks: 0))
    }

    func testAnAnswerFillsItsOwnList() {
        var page = SearchPage()
        page.take(answer(["Calibre"], more: true), list: page.list, offset: 0)
        XCTAssertEqual(page.artists.map(\.name), ["Calibre"])
        XCTAssertEqual(page.offset, 100)
        XCTAssertTrue(page.hasMore)
        page.take(answer([]), list: page.list, offset: 100)
        XCTAssertFalse(page.hasMore)
    }

    func testAnOlderListsAnswerIsDropped() {
        let old = SearchPage()
        // The query changed while the old list's first page loaded: a new list, also at offset 0.
        var page = SearchPage()
        page.take(answer(["Short Tone"]), list: old.list, offset: 0)
        XCTAssertTrue(page.artists.isEmpty)
        XCTAssertEqual(page.offset, 0)
        XCTAssertTrue(page.hasMore, "the new list still loads its first page")
        // Nor does the old list's failed (or cancelled) load stop the new list's spinner.
        page.take(nil, list: old.list, offset: 0)
        XCTAssertTrue(page.hasMore)
        page.take(answer(["First Tone"]), list: page.list, offset: 0)
        XCTAssertEqual(page.artists.map(\.name), ["First Tone"])
    }

    func testAFailedLoadEndsItsList() {
        var page = SearchPage()
        page.take(nil, list: page.list, offset: 0)
        XCTAssertFalse(page.hasMore)
    }

    func testEachListIsNew() {
        XCTAssertNotEqual(SearchPage().list, SearchPage().list)
    }
}
