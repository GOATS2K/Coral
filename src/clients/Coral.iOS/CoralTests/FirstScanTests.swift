import XCTest
@testable import Coral

/// When the library loads during a scan, and when it counts as empty.
@MainActor
final class FirstScanTests: XCTestCase {
    /// A server with scans and a library, and a clock the test moves.
    private final class Server {
        var scans: [Components.Schemas.ScanJobProgress] = []
        var held = false
        var readFails = false
        var loadFails = false
        /// Albums on the server, and on the phone since the last load.
        var albums = 0, loaded = 0
        var reads = 0, loads = 0
        var time = Date(timeIntervalSince1970: 0)
        /// Runs between the read of the scans and the library load.
        var beforeLoad: () -> Void = {}
        /// Runs while the scans are read.
        var whileReading: () -> Void = {}
    }

    private let server = Server()
    private lazy var first: FirstScan = {
        let s = server
        return FirstScan(isEmpty: { s.loaded == 0 }, read: {
            s.reads += 1
            s.whileReading()
            if s.readFails { throw APIError.server("Broken") }
            return .init(scans: s.scans, held: s.held)
        }, load: {
            s.loads += 1
            s.beforeLoad()
            guard !s.loadFails else { return false }
            s.loaded = s.albums
            return true
        }, now: { s.time })
    }()

    private func scan(_ phase: Components.Schemas.ScanPhase, done: Int32 = 0) -> Components.Schemas.ScanJobProgress {
        MusicFoldersDesign.scan(phase, done: done, total: 100)
    }

    func testEmptyNeedsNoScanAndThenALoad() async {
        XCTAssertFalse(first.confirmedEmpty)
        server.beforeLoad = { XCTAssertFalse(self.first.confirmedEmpty, "empty before the library loaded") }
        await first.round()
        XCTAssertTrue(first.confirmedEmpty)
    }

    func testAFailedReadNeverSaysEmpty() async {
        server.readFails = true
        await first.round()
        XCTAssertFalse(first.confirmedEmpty)
        XCTAssertEqual(first.error, "Broken")
        XCTAssertEqual(server.loads, 1, "the music must show without the scans too")
        server.readFails = false
        await first.round()
        XCTAssertNil(first.error)
        XCTAssertTrue(first.confirmedEmpty)
    }

    func testAFailedOrSkippedLoadNeverSaysEmpty() async {
        server.loadFails = true
        await first.round()
        XCTAssertFalse(first.confirmedEmpty)
    }

    /// Queued, listing or reading, by the user or at the server's start, and a held folder.
    func testEveryScanGoingOnIsNotEmpty() async {
        for s in [scan(.waiting), scan(.listing), scan(.reading)] {
            server.scans = [s]
            await first.round()
            XCTAssertTrue(first.state.busy)
            XCTAssertFalse(first.confirmedEmpty)
        }
        server.scans = []; server.held = true
        await first.round()
        XCTAssertEqual(first.state, .waiting)
        XCTAssertFalse(first.confirmedEmpty)
    }

    func testAScanTakesTheEmptyPageAwayUntilTheNextLoad() async {
        await first.round()
        XCTAssertTrue(first.confirmedEmpty)
        server.scans = [scan(.waiting)]
        await first.round()
        XCTAssertFalse(first.confirmedEmpty)
        // It ends between two rounds: its albums come with the load, with no empty page before them.
        server.scans = []; server.albums = 31
        server.beforeLoad = { XCTAssertFalse(self.first.confirmedEmpty) }
        await first.round()
        XCTAssertEqual(server.loaded, 31)
        XCTAssertFalse(first.confirmedEmpty)
    }

    func testAScanWithNothingNewLoadsOnceAtItsEnd() async {
        server.albums = 31; server.loaded = 31
        server.scans = [scan(.reading)]
        for _ in 0..<5 { server.time += 20; await first.round() }
        XCTAssertEqual(server.loads, 0)
        server.scans = []
        await first.round()
        XCTAssertEqual(server.loads, 1)
        // Over: nothing asks again.
        let reads = server.reads
        await first.round()
        XCTAssertEqual(server.loads, 1)
        XCTAssertEqual(server.reads, reads)
    }

    func testAddedTracksLoadTheLibraryAtMostEveryTenSeconds() async {
        server.albums = 1; server.loaded = 1
        server.time += 100
        server.scans = [scan(.reading, done: 10)]
        await first.round()
        XCTAssertEqual(server.loads, 1)
        server.scans = [scan(.reading, done: 20)]
        server.time += 2
        await first.round()
        XCTAssertEqual(server.loads, 1)
        server.time += 8
        await first.round()
        XCTAssertEqual(server.loads, 2)
    }

    /// The first folder is in, the next one still waits: it keeps asking.
    func testAlbumsAndAWaitingFolderKeepItAsking() async {
        server.albums = 31; server.loaded = 31
        server.scans = [scan(.analysing, done: 100), scan(.waiting)]
        await first.round()
        await first.round()
        XCTAssertEqual(server.reads, 2)
        XCTAssertTrue(first.state.busy)
    }

    func testAFailedLoadAtTheEndIsTriedAgain() async {
        server.albums = 31; server.loaded = 31
        server.scans = [scan(.reading)]
        await first.round()
        server.scans = []; server.loadFails = true
        await first.round()
        server.loadFails = false
        await first.round()
        XCTAssertEqual(server.loads, 2)
        await first.round()
        XCTAssertEqual(server.loads, 2)
    }

    func testAnAnswerAfterSignOutChangesNothing() async {
        server.scans = [scan(.waiting)]
        server.whileReading = { self.first.reset() }
        await first.round()
        XCTAssertEqual(first.state, .idle)
        XCTAssertEqual(server.loads, 0)
        server.scans = []; server.whileReading = {}
        server.beforeLoad = { self.first.reset() }
        await first.round()
        XCTAssertFalse(first.confirmedEmpty)
    }
}

/// The same through the app's own requests, on a fake server.
@MainActor
final class FirstScanRequestTests: SignOutTestCase {
    private func answer(role: String, scanHeld: Bool = false) throws {
        server.answer("GetCurrentUser", 200, body: #"{"id":"\#(Self.userA)","username":"anna","role":"\#(role)","hasPassword":true}"#)
        server.answer("GetActiveScans", 200, body: "[]")
        server.answer("AllAlbums", 200, body: "[]")
        server.answer("GetMusicFolders", 200, body: """
            [{"id":"0f000000-0000-0000-0000-00000000000f","path":"/music","trackCount":0,"lastScan":"2026-12-25T00:00:00Z",
              "albumsWithoutName":"FolderName","scanHeld":\(scanHeld)}]
            """)
        try signIn()
    }

    func testAnAdminsHeldFolderIsAScan() async throws {
        try answer(role: "Admin", scanHeld: true)
        await app.firstScan.round()
        XCTAssertNil(app.firstScan.error)
        XCTAssertEqual(app.firstScan.state, .waiting)
        XCTAssertFalse(app.firstScan.confirmedEmpty)
    }

    func testOtherUsersNeverAskForTheFolders() async throws {
        try answer(role: "User")
        await app.firstScan.round()
        XCTAssertTrue(app.firstScan.confirmedEmpty)
        XCTAssertFalse(server.calls.contains("GetMusicFolders"))
    }

    /// The page shows `libraryError` before the empty page.
    func testAFailedLoadAfterTheEmptyPageHasAnError() async throws {
        try answer(role: "User")
        await app.firstScan.round()
        XCTAssertNil(app.libraryError)
        server.answer("AllAlbums", 500, body: #"{"error":"Broken"}"#)
        await app.firstScan.round()
        XCTAssertNotNil(app.libraryError)
    }

    func testSignOutForgetsTheEmptyLibrary() async throws {
        try answer(role: "User")
        await app.firstScan.round()
        app.signOut()
        XCTAssertFalse(app.firstScan.confirmedEmpty)
    }
}
