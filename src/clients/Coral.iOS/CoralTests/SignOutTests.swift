import HTTPTypes
import MediaPlayer
import OpenAPIRuntime
import Synchronization
import XCTest
@testable import Coral

/// Task 488: Sign out stops the music and deletes the downloads, and only the session signed in now can sign the app
/// out. No server: a fake transport answers every request, and mpv's events are fed by hand.
@MainActor
final class SignOutTests: XCTestCase {
    /// Notes each request's operation and answers with what the test sets.
    final class FakeServer: ClientTransport {
        private struct State { var calls: [String] = []; var status: [String: Int] = [:]; var held: Set<String> = []; var bodies: [String: String] = [:]; var paths: [String: [String]] = [:] }
        private let state = Mutex(State())
        var calls: [String] { state.withLock { $0.calls } }
        /// The paths this operation was called with, in order.
        func paths(_ operation: String) -> [String] { state.withLock { $0.paths[operation] ?? [] } }
        /// From now on this operation gets this code.
        func answer(_ operation: String, _ status: Int, body: String = "") { state.withLock { $0.status[operation] = status; $0.bodies[operation] = body } }
        /// This operation is not answered until `release`.
        func hold(_ operation: String) { state.withLock { _ = $0.held.insert(operation) } }
        func release(_ operation: String) { state.withLock { _ = $0.held.remove(operation) } }

        func send(_ request: HTTPRequest, body: HTTPBody?, baseURL: URL, operationID: String) async throws -> (HTTPResponse, HTTPBody?) {
            state.withLock { $0.calls.append(operationID); $0.paths[operationID, default: []].append(request.path ?? "") }
            while state.withLock({ $0.held.contains(operationID) || $0.held.contains("*") }) { try await Task.sleep(for: .milliseconds(5)) }
            let (code, text) = state.withLock { ($0.status[operationID] ?? 204, $0.bodies[operationID] ?? "") }
            return (HTTPResponse(status: .init(code: code), headerFields: text.isEmpty ? [:] : [.contentType: "application/json"]),
                    text.isEmpty ? nil : HTTPBody(text))
        }
    }

    /// A hub that keeps what it is told.
    final class FakeHub: PlaybackHub {
        var calls: [(target: String, args: [any Encodable])] = []
        var stopped = 0
        var answers = true
        override var fresh: Bool { true }
        override func invoke(_ target: String, _ args: any Encodable...) async throws -> Data {
            calls.append((target, args))
            while !answers, stopped == 0 { try await Task.sleep(for: .milliseconds(5)) }
            if stopped > 0 { throw HubError(message: "Disconnected", lostConnection: true) }
            return Data("null".utf8)
        }
        override func stop() { stopped += 1 }
    }

    private static let keys = ["server", "username", "deviceId", "localSignIn", "authLog"]
    private var saved: [String: Any] = [:]
    private var savedTokens: [String: String] = [:]
    private var root: URL!
    private var folder: URL { root.appending(path: "Downloads", directoryHint: .isDirectory) }
    private var marks: UserDefaults!
    private var server: FakeServer!
    private var transfers: FakeTransport!
    private var store: DownloadStore!
    private var app: AppModel!
    private var player: Player!
    private var remote: RemoteControl!

    override func setUp() async throws {
        for k in Self.keys { saved[k] = UserDefaults.standard.object(forKey: k); UserDefaults.standard.removeObject(forKey: k) }
        for k in ["token", "refreshToken"] { savedTokens[k] = Keychain.get(k); Keychain.set(nil, for: k) }
        root = FileManager.default.temporaryDirectory.appending(path: "SignOutTests-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        marks = UserDefaults(suiteName: root.lastPathComponent)
        server = FakeServer()
        await launch()
    }

    /// A fresh app on the same folder, as after a relaunch.
    private func launch(running: [RunningDownload] = []) async {
        transfers = FakeTransport()
        transfers.tasks = running
        store = DownloadStore(database: root.appending(path: "Coral.sqlite"), folder: folder)
        app = AppModel(store: nil, downloads: Downloads(store: store, folder: folder, transport: transfers, defaults: marks),
                       transport: server)
        player = Player(silentOutput: FakeSilentOutput())
        remote = RemoteControl(player: player)
        player.app = app; remote.app = app; app.player = player; app.remote = remote; app.reachability.remote = remote
        player.autoplay = false
        await app.downloads.ready()
        try? await Task.sleep(for: .milliseconds(200))  // mpv's first events
    }

    override func tearDown() async throws {
        server.release("*")
        await app.downloads.ready()
        await store.close()
        app = nil; player = nil; remote = nil
        for k in Self.keys { UserDefaults.standard.set(saved[k], forKey: k) }
        for k in ["token", "refreshToken"] { Keychain.set(savedTokens[k], for: k) }
        marks.removePersistentDomain(forName: root.lastPathComponent)
        try? FileManager.default.removeItem(at: root)
    }

    // MARK: Helpers

    private static let userA = "0a000000-0000-0000-0000-00000000000a", userB = "0b000000-0000-0000-0000-00000000000b"

    private func signIn(id: String = userA, name: String = "anna", token: String = "t1", at url: String = "http://one.test") throws {
        let json = """
            {"user":{"id":"\(id)","username":"\(name)","role":"User","hasPassword":true},
             "deviceId":"0d000000-0000-0000-0000-00000000000d","accessToken":"\(token)","refreshToken":"r-\(token)"}
            """
        try app.start(JSONDecoder().decode(LoginResponse.self, from: Data(json.utf8)), at: XCTUnwrap(URL(string: url)), local: false)
    }

    private func play(seconds: Double = 5) {
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], from: "Test")
        hear(seconds)
    }

    private func hear(_ seconds: Double) {
        player.handleForTesting(.pause(false))
        for t in stride(from: 0, through: seconds + 0.25, by: 0.25) { player.handleForTesting(.timePos(t)) }
    }

    private func eventually(_ what: String, _ condition: () -> Bool) async {
        let end = Date().addingTimeInterval(3)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(condition(), what)
    }

    private var log: [String] { (UserDefaults.standard.stringArray(forKey: "authLog") ?? []).map { String($0.split(separator: " ", maxSplits: 1).last ?? "") } }

    private func assertPlayerEmpty() {
        XCTAssertTrue(player.queue.isEmpty)
        XCTAssertNil(player.index)
        XCTAssertNil(player.current)
        XCTAssertNil(player.publishedNowPlaying)
        XCTAssertNil(MPNowPlayingInfoCenter.default().nowPlayingInfo)
        XCTAssertTrue(player.paused)
        XCTAssertNil(player.playId)
        XCTAssertTrue(player.recommendations.isEmpty)
    }

    // MARK: Music

    func testSignOutStopsTheMusicAndClearsThePlayer() throws {
        try signIn()
        play()
        app.nav.nowPlayingOpen = true
        app.signOut()
        assertPlayerEmpty()
        XCTAssertNil(app.api)
        XCTAssertFalse(app.nav.nowPlayingOpen)
        // The lock screen has nothing to start again.
        player.lockScreen(.play)
        player.lockScreen(.next)
        assertPlayerEmpty()
    }

    func testWhatWasHeardIsSentBeforeTheSessionEnds() async throws {
        try signIn()
        server.hold("LogPlay")
        play()
        player.next()                        // skipped a moment before Sign out: reported too
        hear(3)
        app.signOut()
        XCTAssertNil(app.api, "the sign-in page waited")
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertFalse(server.calls.contains("Logout"))
        server.release("LogPlay")
        await eventually("no logout") { server.calls.contains("Logout") }
        let calls = server.calls.filter { ["LogPlay", "UpdatePlay", "Logout"].contains($0) }
        XCTAssertEqual(calls.filter { $0 == "UpdatePlay" }.count, 2)
        XCTAssertEqual(calls.last, "Logout")
    }

    func testAServerThatNeverAnswersHoldsNothingUp() throws {
        try signIn()
        play()
        server.hold("*")
        let start = Date()
        app.signOut()
        XCTAssertLessThan(Date().timeIntervalSince(start), 0.5)
        XCTAssertNil(app.api)
        assertPlayerEmpty()
    }

    // MARK: 401s

    func testA401OfTheCurrentSessionSignsOut() async throws {
        try signIn()
        play()
        server.answer("UpdatePlay", 401)
        server.answer("Refresh", 401)
        player.handleForTesting(.pause(true))
        await eventually("still signed in") { app.api == nil }
        XCTAssertEqual(server.calls.filter { $0 == "Refresh" }.count, 1, "the refresh didn't go through the fake server")
        assertPlayerEmpty()
        XCTAssertTrue(log.contains("401 on UpdatePlay: signing out"), "\(log)")
    }

    func testALate401OfAnOldSessionChangesNothing() async throws {
        try signIn(token: "t1")
        let old = try XCTUnwrap(app.api)
        app.sessionEnded()
        try signIn(token: "t2")
        play()
        server.answer("ServerVersion", 401)
        _ = try? await old.run { try await $0.serverVersion().ok }
        await eventually("no line for it") { log.contains { $0.hasPrefix("401 on") && $0.hasSuffix("old session, ignored") } }
        XCTAssertEqual(server.calls.filter { $0 == "Refresh" }.count, 1, "the refresh didn't go through the fake server")
        XCTAssertFalse(log.contains { $0.hasSuffix("signing out") })
        XCTAssertNotNil(app.api)
        XCTAssertEqual(player.queue.count, 2)
        XCTAssertEqual(player.current?.track.id, "t1")
        XCTAssertEqual(Keychain.get("token"), "t2")
        XCTAssertEqual(Keychain.get("refreshToken"), "r-t2")
    }

    func testTheLogLines() {
        XCTAssertEqual(SignedInSession.logLine("UpdatePlay", current: true), "401 on UpdatePlay: signing out")
        XCTAssertEqual(SignedInSession.logLine("UpdatePlay", current: false), "401 on UpdatePlay: old session, ignored")
    }

    func testLateNetworkFailuresOfAnOldSessionDontCount() async throws {
        try signIn(token: "t1")
        let session = try XCTUnwrap(app.session)
        app.sessionEnded()
        try signIn(token: "t2")
        // The old session's client, on a server that is gone.
        struct Gone: ClientTransport {
            func send(_ request: HTTPRequest, body: HTTPBody?, baseURL: URL, operationID: String) async throws -> (HTTPResponse, HTTPBody?) { throw URLError(.cannotConnectToHost) }
        }
        let old = session.api(URL(string: "http://one.test")!, token: "t1", refreshToken: nil, transport: Gone())
        for _ in 0..<4 { _ = try? await old.run { try await $0.serverVersion().ok } }
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertFalse(app.reachability.offline)
    }

    func testALateRoleOfAnOldSessionChangesNothing() async throws {
        try signIn()
        app.downloads.account.forget()
        server.answer("GetCurrentUser", 200, body: #"{"id":"\#(Self.userA)","username":"anna","role":"Admin","hasPassword":true}"#)
        server.hold("GetCurrentUser")
        let load = Task { await app.loadLibrary() }
        await eventually("not asked") { server.calls.contains("GetCurrentUser") }
        app.sessionEnded()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        server.release("GetCurrentUser")
        await load.value
        XCTAssertNil(app.role)
        XCTAssertEqual(app.downloads.account.userId, Self.userB)
    }

    // MARK: Play on

    func testTheLastReportSaysPausedAndDisconnectDoesNotCutItOff() async throws {
        try signIn()
        play(seconds: 5)
        let item = try XCTUnwrap(player.current?.id.hub), hub = FakeHub(url: { nil })
        hub.answers = false
        remote.connectedForTesting(hub)
        app.signOut()
        remote.disconnect()                  // CoralApp's, a moment later
        await eventually("nothing sent") { !hub.calls.isEmpty }
        XCTAssertEqual(hub.stopped, 0, "the hub closed before the report was sent")
        XCTAssertEqual((hub.calls.first?.args.first as? [HubItemReport])?.count, 2, "the queue from before the clear")
        hub.answers = true
        await eventually("the hub stayed open") { hub.stopped > 0 }
        let state = try XCTUnwrap(hub.calls.last?.args.first as? HubStateReport)
        XCTAssertFalse(state.isPlaying)
        XCTAssertEqual(state.currentItemId, item)
        XCTAssertEqual(Double(state.positionMs), 5250, accuracy: 300)
    }

    func testThePausedReportIsSentWithNothingToPlayToo() async throws {
        try signIn()
        let hub = FakeHub(url: { nil })
        remote.connectedForTesting(hub)
        app.signOut()
        await eventually("the hub stayed open") { hub.stopped > 0 }
        let state = try XCTUnwrap(hub.calls.last?.args.first as? HubStateReport)
        XCTAssertFalse(state.isPlaying)
        XCTAssertNil(state.currentItemId)
    }

    func testAHubThatNeverAnswersClosesAfterTheLimit() async throws {
        try signIn()
        play()
        let hub = FakeHub(url: { nil })
        hub.answers = false
        remote.connectedForTesting(hub)
        app.signOut()
        await eventually("the hub stayed open") { hub.stopped > 0 }
    }

    func testAnotherDeviceThatPlaysGoesOn() async throws {
        let h = RemoteFixture.make()
        let hub = FakeHub(url: { nil })
        h.remote.connectedForTesting(hub)
        h.remote.leave()
        h.player.signedOut()
        await h.player.silence.settled()
        XCTAssertTrue(h.sent.all.isEmpty)
        XCTAssertTrue(hub.calls.isEmpty)
        XCTAssertEqual(hub.stopped, 1)
        XCTAssertNil(h.player.current)
        XCTAssertFalse(h.player.isRemote)
        XCTAssertNil(h.player.publishedNowPlaying)
    }

    // MARK: Downloads

    private static func track(_ n: Int) -> Track {
        Track(id: String(format: "00000000-0000-0000-0000-%012d", n), title: "Track \(n)", durationInSeconds: 200, trackNumber: Int32(n),
              discNumber: 1, sortIndex: Int32(n), album: .init(id: "a1", name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private func file(_ n: Int) -> URL { folder.appending(path: "\(Self.track(n).id).flac") }
    private var files: Set<String> { Set((try? FileManager.default.contentsOfDirectory(atPath: folder.path)) ?? []) }

    /// Track 1 on the phone, track 2 downloading, and a file that isn't Coral's.
    private func download() async throws {
        let d = app.downloads
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        d.apply(jobId: "0c000000-0000-0000-0000-00000000000c", entries: [1, 2].map {
            .init(track: Self.track($0), container: "flac", size: 10, status: "Ready", link: "http://one.test/l/\($0)")
        }, to: "track:\(Self.track(1).id)")
        try Data(repeating: 1, count: 10).write(to: file(1))
        try Data("mine".utf8).write(to: folder.appending(path: "notes.txt"))
        d.landed(Self.track(1).id, "flac", size: 10)
        d.run()
        await eventually("nothing started") { transfers.started.contains { $0.tag.track == Self.track(2).id } }
        _ = await store.flush()
    }

    private func assertDownloadsGone() async {
        XCTAssertTrue(app.downloads.items.isEmpty)
        XCTAssertEqual(app.downloads.bytesOnDisk, 0)
        XCTAssertTrue(app.downloads.flights.isEmpty)
        await app.downloads.ready()
        XCTAssertEqual(files, ["notes.txt"])
        XCTAssertFalse(app.downloads.account.deleting)
        let rows = await store.load().items
        XCTAssertTrue(rows.isEmpty)
    }

    func testSignOutDeletesFinishedAndRunningDownloads() async throws {
        try signIn()
        try await download()
        // Track 2 lands while its cancelled task ends.
        let late = file(2)
        transfers.ending = { try? Data(repeating: 2, count: 10).write(to: late) }
        app.signOut()
        XCTAssertNil(app.api)
        XCTAssertTrue(transfers.cancelledAll)
        XCTAssertTrue(app.downloads.account.deleting)
        await assertDownloadsGone()
        await eventually("no logout") { server.calls.contains("Logout") }
        XCTAssertEqual(server.calls.filter { ["CancelSyncJob", "Logout"].contains($0) }, ["CancelSyncJob", "Logout"])
    }

    func testClosedDuringTheDeleteTheNextLaunchFinishesIt() async throws {
        try signIn()
        try await download()
        // As the app is closed right after Sign out: the mark is saved, and nothing is deleted yet.
        await store.close()
        DownloadsAccount(defaults: marks).mark(deleting: true)
        let tag = DownloadTag(item: "track:\(Self.track(1).id)", track: Self.track(2).id, container: "flac")
        await launch(running: [RunningDownload(id: 7, tag: tag, bytes: 5)])
        await eventually("the saved session didn't use the fake server") { server.calls.contains("GetCurrentUser") }
        XCTAssertTrue(transfers.cancelledAll)
        await assertDownloadsGone()
    }

    func testA401ThenTheSameUserKeepsTheDownloads() async throws {
        try signIn()
        try await download()
        app.sessionEnded()
        XCTAssertEqual(app.downloads.flights.count, 1)
        try signIn(token: "t2", at: "http://one-by-ip.test")
        await app.downloads.ready()
        XCTAssertFalse(transfers.cancelledAll)
        XCTAssertEqual(app.downloads.items.count, 1)
        XCTAssertNotNil(app.downloads.local(Self.track(1).id))
        XCTAssertEqual(app.downloads.flights.count, 1)
        XCTAssertTrue(files.contains(file(1).lastPathComponent))
        XCTAssertFalse(server.calls.contains("CancelSyncJob"))
    }

    func testA401ThenAnotherUserDeletesThem() async throws {
        try signIn()
        try await download()
        app.sessionEnded()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        // At once, before anything is drawn for the new account.
        await assertDownloadsGone()
        XCTAssertNotNil(app.api)
    }

    func testA401WithNoSavedIdComparesTheUsername() async throws {
        try signIn()
        try await download()
        app.sessionEnded()
        app.downloads.account.forget()
        try signIn(token: "t2", at: "http://one-by-ip.test")
        XCTAssertEqual(app.downloads.items.count, 1)
        XCTAssertEqual(app.downloads.account.userId, Self.userA)

        app.sessionEnded()
        app.downloads.account.forget()
        try signIn(id: Self.userB, name: "bo", token: "t3")
        await assertDownloadsGone()
    }

    func testWhoseDownloadsTheyAre() {
        func other(_ savedId: String?, _ lastName: String?) -> Bool {
            let account = DownloadsAccount(defaults: marks)
            if let savedId { account.save(savedId) } else { account.forget() }
            return account.isOther(id: "a", name: "anna", lastName: lastName)
        }
        XCTAssertFalse(other("a", "old name"))
        XCTAssertTrue(other("b", "anna"))
        XCTAssertFalse(other(nil, "anna"))
        XCTAssertTrue(other(nil, "bo"))
        XCTAssertFalse(other(nil, nil))
        XCTAssertFalse(other(nil, ""))
    }

    /// A job the server is still making at Sign out: cancelled when its answer comes, before the session ends.
    func testAJobStillBeingMadeIsCancelledBeforeTheSessionEnds() async throws {
        try signIn()
        server.answer("SyncTrack", 201, body: #"{"id":"0c000000-0000-0000-0000-0000000000cc","scope":"Track","scopeId":"\#(Self.track(1).id)","delivery":"original","quality":"original","status":"Ready","createdAt":"2026-12-24T10:00:00Z","tracks":[]}"#)
        server.hold("SyncTrack")
        app.downloads.download(track: Self.track(1), artwork: nil, quality: "original")
        await eventually("no job asked for") { server.calls.contains("SyncTrack") }
        app.signOut()
        XCTAssertNil(app.api)
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertFalse(server.calls.contains("Logout"))
        server.release("SyncTrack")
        await eventually("no logout") { server.calls.contains("Logout") }
        // The sign-in's resume() can ask for the same job a second time: each one is cancelled.
        let made = server.calls.filter { $0 == "SyncTrack" }.count
        XCTAssertEqual(server.calls.filter { $0 == "CancelSyncJob" }.count, made)
        XCTAssertEqual(server.calls.last, "Logout")
        XCTAssertTrue(app.downloads.items.isEmpty)
        XCTAssertTrue(app.downloads.failed.isEmpty)
    }

    /// Sign out waits for the saved list before it decides whether to ask.
    func testTheSizeIsKnownOnceTheListIsLoaded() async throws {
        try signIn()
        try await download()
        await store.close()
        let again = DownloadStore(database: root.appending(path: "Coral.sqlite"), folder: folder)
        let d = Downloads(store: again, folder: folder, transport: FakeTransport(), defaults: marks)
        XCTAssertEqual(d.bytesOnDisk, 0)
        await d.listed()
        XCTAssertEqual(d.bytesOnDisk, 10)
        await again.close()
    }

    /// An index.json the import couldn't read goes too: a later build could bring its downloads back.
    func testAnOldListGoesToo() async throws {
        try signIn()
        try await download()
        try Data("not a list".utf8).write(to: folder.appending(path: "index.json"))
        app.signOut()
        await assertDownloadsGone()
    }

    func testRemoveAllKeepsOtherFilesToo() async throws {
        try signIn()
        try await download()
        app.downloads.removeAll()
        await assertDownloadsGone()
        XCTAssertNotNil(app.api)
    }

    func testNewDownloadsWaitForTheDeleteAndStay() async throws {
        try signIn()
        try await download()
        let before = transfers.started.count
        let landed = Atomic(false)
        transfers.ending = { while !landed.load(ordering: .relaxed) { try? await Task.sleep(for: .milliseconds(5)) } }
        app.signOut()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        app.downloads.download(track: Self.track(3), artwork: nil, quality: "original")
        app.downloads.apply(jobId: "j", entries: [.init(track: Self.track(3), container: "flac", size: 10, status: "Ready", link: "http://one.test/l/3")],
                            to: "track:\(Self.track(3).id)")
        app.downloads.run()
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertEqual(transfers.started.count, before, "started before the delete was finished")
        landed.store(true, ordering: .relaxed)
        await eventually("never started") { transfers.started.count == before + 1 }
        let rows = await store.load().items
        XCTAssertEqual(rows.count, 1, "the new download's row")
    }
}
