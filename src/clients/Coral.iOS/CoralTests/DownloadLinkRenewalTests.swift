import HTTPTypes
import OpenAPIRuntime
import Synchronization
import XCTest
@testable import Coral

/// Task 493: a download whose link the server refuses gets a new link when someone is signed in, and waits for the
/// next sign-in when nobody is. No server: fakes answer the API and the transfers.
@MainActor
final class DownloadLinkRenewalTests: XCTestCase {
    /// Sends each request to the server set at that moment.
    private final class Route: ClientTransport {
        private let server: Mutex<SignOutTests.FakeServer>
        init(_ s: SignOutTests.FakeServer) { server = Mutex(s) }
        func change(to s: SignOutTests.FakeServer) { server.withLock { $0 = s } }
        func send(_ request: HTTPRequest, body: HTTPBody?, baseURL: URL, operationID: String) async throws -> (HTTPResponse, HTTPBody?) {
            try await server.withLock { $0 }.send(request, body: body, baseURL: baseURL, operationID: operationID)
        }
    }

    private static let keys = ["server", "username", "deviceId", "localSignIn", "authLog"]
    private static let userA = "0a000000-0000-0000-0000-00000000000a", userB = "0b000000-0000-0000-0000-00000000000b"
    private static let album = "00000000-0000-0000-0000-0000000000a1"
    private static let item = "album:\(album)"

    private var saved: [String: Any] = [:]
    private var savedTokens: [String: String] = [:]
    private var root: URL!
    private var folder: URL { root.appending(path: "Downloads", directoryHint: .isDirectory) }
    private var server: SignOutTests.FakeServer!
    private var route: Route!
    private var transfers: FakeTransport!
    private var store: DownloadStore!
    private var app: AppModel!
    private var clock = Date.now
    private var downloads: Downloads { app.downloads }

    /// Signed in, with an album of 3 tracks: track 1 is on the phone, tracks 2 and 3 download from old links.
    override func setUp() async throws {
        for k in Self.keys { saved[k] = UserDefaults.standard.object(forKey: k); UserDefaults.standard.removeObject(forKey: k) }
        for k in ["token", "refreshToken"] { savedTokens[k] = Keychain.get(k); Keychain.set(nil, for: k) }
        root = FileManager.default.temporaryDirectory.appending(path: "DownloadLinkRenewalTests-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        server = .init()
        route = Route(server)
        transfers = FakeTransport()
        store = DownloadStore(database: root.appending(path: "Coral.sqlite"), folder: folder)
        app = AppModel(store: nil, downloads: Downloads(store: store, folder: folder, transport: transfers, defaults: UserDefaults(suiteName: root.lastPathComponent)!),
                       transport: route)
        downloads.date = { [unowned self] in clock }
        await downloads.ready()
        try signIn()
        // The sign-in's resume() has run: later it would ask for the album's job a second time.
        try await Task.sleep(for: .milliseconds(50))

        server.answer("SyncAlbum", 201, body: Self.job("old", id: Self.oldJob))
        let album = Album(id: Self.album, name: "Album", artists: [], releaseYear: 1991, createdAt: .now, favorited: false)
        downloads.download(album: album, tracks: (1...3).map(Self.track), quality: "original")
        await eventually("nothing started") { transfers.started.count == 3 }
        try Data(repeating: 1, count: 10).write(to: folder.appending(path: "\(Self.id(1)).flac"))
        transfers.emit(.finished(id: try XCTUnwrap(transfers.id(of: Self.id(1))), tag: tag(1), status: 200, size: 10))
        await drain()
        server.answer("SyncAlbum", 201, body: Self.job("new"))
    }

    override func tearDown() async throws {
        server.release("SyncAlbum")
        BackgroundEvents.handler = nil
        await downloads.ready()
        await store.close()
        app = nil
        for k in Self.keys { UserDefaults.standard.set(saved[k], forKey: k) }
        for k in ["token", "refreshToken"] { Keychain.set(savedTokens[k], for: k) }
        UserDefaults.standard.removePersistentDomain(forName: root.lastPathComponent)
        try? FileManager.default.removeItem(at: root)
    }

    // MARK: Helpers

    private static func id(_ n: Int) -> String { String(format: "00000000-0000-0000-0000-%012d", n) }
    private static func track(_ n: Int) -> Track {
        Track(id: id(n), title: "Track \(n)", durationInSeconds: 200, trackNumber: Int32(n), discNumber: 1, sortIndex: Int32(n),
              album: .init(id: album, name: "Album"), artists: [], genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private static let oldJob = "0c000000-0000-0000-0000-0000000000c1", newJob = "0c000000-0000-0000-0000-0000000000c2"

    /// The server's job for the album, with links that end in `link`.
    private static func job(_ link: String, id job: String = newJob, tracks count: Int = 3) -> String {
        let tracks = (1...count).map { n in """
            {"track":{"id":"\(id(n))","title":"Track \(n)","durationInSeconds":200,"trackNumber":\(n),"discNumber":1,"sortIndex":\(n),
              "artists":[],"album":{"id":"\(album)","name":"Album","artists":[],"releaseYear":1991,"createdAt":"2026-12-24T10:00:00Z","favorited":false},
              "genres":[],"favorited":false,"format":{"sampleRate":44100,"bitrate":1000}},
             "searchText":"","status":"Ready","codec":"flac","container":"flac","transcoded":false,"fileSizeInBytes":10,"link":"http://one.test/l/\(n)/\(link)"}
            """ }
        return """
            {"id":"\(job)","scope":"Album","scopeId":"\(album)","delivery":"original","quality":"original",
             "status":"Ready","createdAt":"2026-12-24T10:00:00Z","tracks":[\(tracks.joined(separator: ","))]}
            """
    }

    private func signIn(id: String = userA, name: String = "anna", token: String = "t1") throws {
        let json = """
            {"user":{"id":"\(id)","username":"\(name)","role":"User","hasPassword":true},
             "deviceId":"0d000000-0000-0000-0000-00000000000d","accessToken":"\(token)","refreshToken":"r-\(token)"}
            """
        try app.start(JSONDecoder().decode(LoginResponse.self, from: Data(json.utf8)), at: XCTUnwrap(URL(string: "http://one.test")), local: false)
    }

    private func tag(_ n: Int) -> DownloadTag { DownloadTag(item: Self.item, track: Self.id(n), container: "flac") }

    /// The server's answer to the track's running transfer, handled.
    private func answer(_ n: Int, _ status: Int) async throws {
        transfers.emit(.finished(id: try XCTUnwrap(transfers.id(of: Self.id(n))), tag: tag(n), status: status, size: 0))
        await drain()
    }

    /// Waits until every event sent before it is handled, and the runner ended.
    private func drain() async {
        let done = expectation(description: "events handled")
        BackgroundEvents.handler = { done.fulfill() }
        transfers.emit(.allDelivered)
        await fulfillment(of: [done], timeout: 5)
        await downloads.runnerEnded()
    }

    private func eventually(_ what: String, _ condition: () -> Bool) async {
        let end = Date().addingTimeInterval(3)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(condition(), what)
    }

    private var jobs: Int { server.calls.filter { $0 == "SyncAlbum" }.count }
    /// The links the transfers after the first 3 started with.
    private var startedAgain: [String] { transfers.urls.dropFirst(3).map(\.path) }
    private var entries: [Downloads.Entry] { downloads.items.first?.entries ?? [] }

    private func assertTheFinishedFileStays(line: UInt = #line) {
        XCTAssertNotNil(downloads.local(Self.id(1)), line: line)
        XCTAssertTrue(FileManager.default.fileExists(atPath: folder.appending(path: "\(Self.id(1)).flac").path), line: line)
    }

    // MARK: Signed in

    func testAnExpiredLinkGetsANewOne() async throws {
        try await answer(2, 401)
        XCTAssertEqual(jobs, 2, "one new job for both tracks")
        XCTAssertEqual(startedAgain, ["/l/2/new", "/l/3/new"])
        XCTAssertNil(entries[1].error)
        assertTheFinishedFileStays()
        // The replaced job goes, after the new one is made.
        await eventually("the old job stays on the server") { server.calls.contains("CancelSyncJob") }
        XCTAssertEqual(server.paths("CancelSyncJob").map { ($0 as NSString).lastPathComponent.lowercased() }, [Self.oldJob])
        XCTAssertEqual(server.calls.filter { ["SyncAlbum", "CancelSyncJob"].contains($0) }, ["SyncAlbum", "SyncAlbum", "CancelSyncJob"])
    }

    /// The new link worked, and ends after its own 24 h: it gets a new one, as the first did.
    func testALinkThatExpiresAgainADayLaterGetsANewOne() async throws {
        for round in 1...3 {
            try await answer(2, 401)
            XCTAssertEqual(jobs, 1 + round)
            XCTAssertEqual(startedAgain.count, 2 * round)
            XCTAssertNil(entries[1].error)
            clock += 24 * 3600
        }
    }

    func testTwoAndThreeRefusedTracksEndAfterOneRound() async throws {
        for count in [2, 3] {
            // The server's new job also lists a fourth track in the second round.
            if count == 3 {
                server.answer("SyncAlbum", 201, body: Self.job("new", tracks: 4))
                downloads.retry(downloads.items[0])
                await eventually("Retry did nothing") { downloads.flights.count == 3 }
            }
            let (asked, started) = (jobs, transfers.started.count)
            let refused = Array(2...(count + 1))
            try await answer(2, 404)
            for n in refused { try await answer(n, 404) }
            XCTAssertEqual(jobs, asked + 1, "\(count) tracks: one new job")
            XCTAssertEqual(transfers.started.count, started + count, "\(count) tracks: each started once more")
            XCTAssertEqual(refused.map { entries[$0 - 1].error }, Array(repeating: "HTTP 404", count: count))
            XCTAssertTrue(downloads.flights.isEmpty)
            assertTheFinishedFileStays()
        }
    }

    /// Track 2 failed. Hours later track 3's link expires: its new job doesn't start track 2 again.
    func testAnotherTracksNewJobDoesNotStartAFailedTrack() async throws {
        try await answer(2, 404)
        try await answer(2, 404)
        clock += 24 * 3600
        try await answer(3, 401)
        XCTAssertEqual(jobs, 3)
        XCTAssertEqual(startedAgain, ["/l/2/new", "/l/3/new", "/l/3/new"])
        XCTAssertEqual(entries[1].error, "HTTP 404")
        XCTAssertNil(entries[2].error)
    }

    func testANewLinkThatIsRefusedTooFailsTheTrack() async throws {
        try await answer(2, 401)
        try await answer(2, 401)
        XCTAssertEqual(jobs, 2)
        XCTAssertEqual(startedAgain, ["/l/2/new", "/l/3/new"], "no third request")
        XCTAssertEqual(entries[1].error, "HTTP 401")

        // Retry starts over: a new job, and a refusal gets a new link once more.
        downloads.retry(downloads.items[0])
        await eventually("Retry did nothing") { startedAgain.count == 3 }
        XCTAssertEqual(jobs, 3)
        try await answer(2, 401)
        XCTAssertEqual(jobs, 4)
    }

    /// Both running tasks are refused when the links expire: the album is planned again once, and late answers from
    /// replaced tasks change nothing.
    func testAnswersFromReplacedTasksChangeNothing() async throws {
        let old = try XCTUnwrap(transfers.id(of: Self.id(3)))
        transfers.emit(.finished(id: try XCTUnwrap(transfers.id(of: Self.id(2))), tag: tag(2), status: 401, size: 0))
        transfers.emit(.finished(id: old, tag: tag(3), status: 401, size: 0))
        await drain()
        XCTAssertEqual(transfers.cancelled, [old], "the other old task is cancelled once")
        XCTAssertEqual(jobs, 2, "planned again once")
        transfers.emit(.finished(id: old, tag: tag(3), status: 500, size: 0))
        await drain()
        XCTAssertEqual(transfers.cancelled, [old], "the new tasks keep running")
        XCTAssertNil(entries[2].error, "a replaced task's error doesn't fail the track")
        XCTAssertEqual(downloads.downloadingTracks, [Self.id(2), Self.id(3)])
    }

    /// An old task that brings the file after new links came: the file is kept and the new task goes, so nothing is
    /// downloaded twice.
    func testAFileFromAReplacedTaskEndsTheNewOne() async throws {
        let old = try XCTUnwrap(transfers.id(of: Self.id(3)))
        try await answer(2, 401)
        let new = try XCTUnwrap(transfers.id(of: Self.id(3)))
        XCTAssertNotEqual(new, old)
        try Data(count: 20).write(to: folder.appending(path: "\(Self.id(3)).flac"))
        transfers.emit(.finished(id: old, tag: tag(3), status: 200, size: 20))
        await drain()
        XCTAssertNotNil(downloads.local(Self.id(3)), "the file is kept")
        XCTAssertTrue(transfers.cancelled.contains(new), "the new task for the same file goes")
        XCTAssertFalse(downloads.downloadingTracks.contains(Self.id(3)))
        XCTAssertEqual(startedAgain, ["/l/2/new", "/l/3/new"], "not started a third time")
    }

    // MARK: Signed out

    func testARefusedLinkWaitsForTheSameAccount() async throws {
        for (n, status) in [404, 401, 403, 410].enumerated() {
            let (asked, started) = (jobs, transfers.started.count)
            app.sessionEnded()
            try await answer(2, status)
            downloads.run()
            await downloads.runnerEnded()
            XCTAssertEqual(transfers.started.count, started, "HTTP \(status): started again with nobody signed in")
            XCTAssertTrue(downloads.flights.isEmpty)
            XCTAssertEqual(downloads.failed, [Self.item], "it waits")
            XCTAssertNil(entries[1].error)
            assertTheFinishedFileStays()

            try signIn(token: "t\(n + 2)")
            await eventually("HTTP \(status): no new links") { transfers.started.count == started + 2 }
            await drain()
            XCTAssertEqual(jobs, asked + 1, "one job")
            XCTAssertEqual(transfers.started.count, started + 2)
            XCTAssertTrue(downloads.failed.isEmpty)
            assertTheFinishedFileStays()
        }
        XCTAssertTrue(startedAgain.allSatisfy { $0.hasSuffix("/new") }, "an old link was used again: \(startedAgain)")
    }

    /// Refused twice, the second time after a 401 ended the session: the sign-in starts over, so its links count as
    /// the first ones.
    func testTheSignInForgetsEarlierRefusals() async throws {
        try await answer(2, 401)
        app.sessionEnded()
        try await answer(2, 401)
        XCTAssertNil(entries[1].error, "it waits")
        try signIn(token: "t2")
        await eventually("no new links") { startedAgain.count == 4 }
        XCTAssertTrue(downloads.renewed.isEmpty, "the mark was there when the new links started")
        try await answer(2, 401)
        XCTAssertNil(entries[1].error)
        XCTAssertEqual(startedAgain.count, 6, "one more round")
        try await answer(2, 401)
        XCTAssertEqual(entries[1].error, "HTTP 401")
        XCTAssertEqual(startedAgain.count, 6)
    }

    func testAnotherAccountDeletesAWaitingDownload() async throws {
        app.sessionEnded()
        try await answer(2, 401)
        try signIn(id: Self.userB, name: "bo", token: "t2")
        await downloads.ready()
        await drain()
        XCTAssertTrue(downloads.items.isEmpty)
        XCTAssertEqual(jobs, 1)
        XCTAssertEqual(startedAgain, [])
    }

    /// Stop keeps what is on the phone: the next sign-in doesn't bring the stopped tracks back.
    func testAStoppedDownloadStaysStopped() async throws {
        app.sessionEnded()
        try await answer(2, 401)
        downloads.stopQueue()
        try signIn(token: "t2")
        await downloads.ready()
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertEqual(jobs, 1)
        XCTAssertEqual(entries.map(\.track.id), [Self.id(1)])
        assertTheFinishedFileStays()
    }

    /// The old session asks for new links and ends. Its answer comes after the next sign-in got new links.
    func testALateFailureOfTheOldSessionChangesNothing() async throws {
        let late = SignOutTests.FakeServer()
        late.answer("SyncAlbum", 500)
        late.hold("SyncAlbum")
        app.sessionEnded()
        route.change(to: late)
        try signIn(token: "t2")
        await downloads.ready()
        transfers.emit(.finished(id: try XCTUnwrap(transfers.id(of: Self.id(2))), tag: tag(2), status: 401, size: 0))
        await eventually("no job asked for") { late.calls.contains("SyncAlbum") }

        app.sessionEnded()
        route.change(to: server)
        try signIn(token: "t3")
        await eventually("no new links") { startedAgain == ["/l/2/new", "/l/3/new"] }
        late.release("SyncAlbum")
        await drain()
        XCTAssertTrue(downloads.failed.isEmpty)
        XCTAssertEqual(downloads.flights.count, 2)
        XCTAssertEqual(jobs, 2)
    }
}
