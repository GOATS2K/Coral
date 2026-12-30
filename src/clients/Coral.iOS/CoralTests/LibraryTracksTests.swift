import XCTest
@testable import Coral

/// The Tracks page's list against a fake server: pages, new sorts and texts, and the downloaded tracks in its place.
@MainActor
final class LibraryTracksTests: TracksTestCase {
    private var library: LibraryTracks { app.library }

    func testTheListComesInPages() async {
        server.setCount(450)
        await library.show(.init())
        XCTAssertEqual(library.list?.tracks.map(\.id), (0..<200).map { "t\($0)" })
        XCTAssertEqual(library.list?.total, 450)
        XCTAssertEqual(library.total, 450)
        library.more()
        library.more()  // a second row at the end asks for nothing more
        XCTAssertTrue(library.loadingMore)
        await eventually("no second page") { [self] in !library.loadingMore }
        library.more()
        await eventually("no last page") { [self] in !library.loadingMore }
        XCTAssertEqual(library.list?.tracks.map(\.id), (0..<450).map { "t\($0)" })
        library.more()
        XCTAssertFalse(library.loadingMore, "the list has ended")
        XCTAssertEqual(server.tracksCalls.map(\.offset), [0, 200, 400])
        XCTAssertEqual(server.tracksCalls.map(\.limit), [200, 200, 200])
    }

    func testFindAndSortAskTheServer() async {
        await library.show(.init())
        await library.show(.init(sort: "artist", find: " Track 001 "))
        XCTAssertEqual(server.tracksCalls.last, .init(operation: "TrackPage", find: "Track 001", sort: "Artist", offset: 0, limit: 200))
        XCTAssertEqual(library.list?.total, 10)
        XCTAssertEqual(library.total, 1_000, "the library's count stays")
        // The text goes: the list from before is back without a request.
        let calls = server.tracksCalls.count
        await library.show(.init())
        XCTAssertEqual(library.list?.tracks.count, 200)
        XCTAssertEqual(server.tracksCalls.count, calls)
    }

    /// An answer for a text that was replaced changes nothing, and neither do more rows of the old list.
    func testAnOlderAnswerIsDropped() async {
        await library.show(.init())
        server.hold("TrackPage")
        library.more()
        let old = Task { await library.show(.init(find: "Track 000")) }
        await eventually("the first text was not asked") { [self] in server.tracksCalls.last?.find == "Track 000" }
        let new = Task { await library.show(.init(find: "Track 0011")) }
        await eventually("the second text was not asked") { [self] in server.tracksCalls.last?.find == "Track 0011" }
        XCTAssertEqual(library.list?.tracks.count, 200, "the old rows stay until the answer")
        server.release("TrackPage")
        await old.value; await new.value
        try? await Task.sleep(for: .milliseconds(50))
        XCTAssertEqual(library.list?.tracks.map(\.id), ["t11"])
        XCTAssertFalse(library.loadingMore)
    }

    /// The old rows stay on screen while a new list loads. Scrolled to their end, they add nothing to the new list.
    func testOldRowsAddNothingToANewList() async {
        await library.show(.init())
        server.hold("TrackPage")
        let new = Task { await library.show(.init(find: "Track 000")) }
        await eventually("the text was not asked") { [self] in server.tracksCalls.last?.find == "Track 000" }
        library.more()
        try? await Task.sleep(for: .milliseconds(50))
        server.release("TrackPage")
        await new.value
        await eventually("still loading") { [self] in !library.loadingMore }
        XCTAssertEqual(library.list?.tracks.count, 10)
        XCTAssertEqual(library.list?.total, 10)
    }

    func testDownloadedTracksShowUntilTheServerAnswers() async {
        download([TracksServer.track(7), TracksServer.track(3)])
        server.hold("TrackPage")
        let load = Task { await library.show(.init()) }
        await eventually("no downloaded tracks") { [self] in library.list != nil }
        XCTAssertEqual(library.list?.source, .downloaded)
        XCTAssertEqual(library.list?.tracks.map(\.id), ["t3", "t7"])
        server.release("TrackPage")
        await load.value
        XCTAssertEqual(library.list?.source, .server)
        XCTAssertNil(library.tracksError)
    }

    func testAFailedLoadKeepsTheDownloadedTracksAndTriesAgain() async {
        download([TracksServer.track(7)])
        server.fail("TrackPage")
        await library.show(.init())
        XCTAssertEqual(library.list?.source, .downloaded)
        XCTAssertNotNil(library.tracksError)
        server.fail("TrackPage", false)
        await library.resume()
        XCTAssertEqual(library.list?.source, .server)
        XCTAssertNil(library.tracksError)
    }

    func testAFailedLoadWithNothingOnThePhoneShowsTheError() async {
        server.fail("TrackPage")
        await library.show(.init())
        XCTAssertNil(library.list)
        XCTAssertNotNil(library.tracksError)
    }

    /// Offline the rows on screen stay. A new sort or text shows the downloaded tracks. Back online the server's list is back.
    func testOffline() async {
        await library.show(.init())
        download([TracksServer.track(7), TracksServer.track(12)])
        await goOffline()
        await library.show(.init())
        XCTAssertEqual(library.list?.source, .server)
        library.more()
        XCTAssertFalse(library.loadingMore)
        let calls = server.tracksCalls.count
        await library.show(.init(find: "0012"))
        XCTAssertEqual(library.list?.source, .downloaded)
        XCTAssertEqual(library.list?.tracks.map(\.id), ["t12"])
        XCTAssertEqual(server.tracksCalls.count, calls, "offline asked the server")
        await goOnline()
        await library.resume()
        XCTAssertEqual(library.list?.source, .server)
        XCTAssertEqual(library.list?.total, 1)
    }

    /// Recently modified offline: the server's order of the downloaded tracks, also after a new start. The list loads
    /// again when a file changed, with the same number of tracks.
    func testRecentlyModified() async {
        let folder = FileManager.default.temporaryDirectory.appending(path: UUID().uuidString, directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        defer { try? FileManager.default.removeItem(at: folder) }
        let store = LibraryStore(database: folder.appending(path: "Coral.sqlite"), offline: folder, defaults: folder.lastPathComponent)
        func load(modified at: Double) async {
            var album = AlbumOrderTests.album("al", "Album", "Burial", year: 2007)
            album.modifiedAt = Date(timeIntervalSince1970: at)
            await app.loadLibrary { [album] in .init(albums: [album], artists: []) }
        }
        let query = TrackQuery(sort: TrackQuery.modified)
        await load(modified: 100)
        await library.show(query)
        await library.show(query)
        XCTAssertEqual(server.tracksCalls.map(\.sort), ["Modified"])
        await load(modified: 200)
        await library.show(query)
        XCTAssertEqual(server.tracksCalls.count, 2, "the old order stayed")

        download([TracksServer.track(3), TracksServer.track(7), TracksServer.track(5)])
        let order = ModifiedOrder(store: store)
        order.app = app
        await order.refresh()
        await order.refresh()
        XCTAssertEqual(server.calls.filter { $0.operation == "TrackIds" }.count, 1, "asked again with nothing new")
        let saved = await store.load()
        app.modifiedOrder.apply(saved: saved.modifiedPlaces, mark: saved.modifiedMark)
        await goOffline()
        await library.show(.init(sort: TrackQuery.modified, find: "Track"))
        XCTAssertEqual(library.list?.tracks.map(\.id), ["t7", "t5", "t3"])
        await store.close()
    }

    func testMoreRowsComeWhenBackOnline() async {
        await library.show(.init())
        await goOffline()
        library.more()
        await goOnline()
        await library.resume()
        await eventually("no more rows") { [self] in library.list?.tracks.count == 400 }
    }

    func testANewCountLoadsTheListAgain() async {
        await library.show(.init())
        server.setCount(1_001)
        await library.loadTotal()
        XCTAssertEqual(library.total, 1_001)
        XCTAssertEqual(server.tracksCalls.last?.limit, 1)
        XCTAssertEqual(library.list?.total, 1_000, "the rows on screen stay")
        await library.show(.init())
        XCTAssertEqual(library.list?.total, 1_001)
    }

    func testAnAnswerAfterSignOutChangesNothing() async {
        server.hold("TrackPage")
        let load = Task { await library.show(.init()) }
        await eventually("nothing asked") { [self] in !server.tracksCalls.isEmpty }
        app.signOut()
        server.release("TrackPage")
        await load.value
        XCTAssertNil(library.list)
        XCTAssertNil(library.total)
        XCTAssertNil(library.tracksError)
    }
}
