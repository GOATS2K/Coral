import HTTPTypes
import MediaPlayer
import OpenAPIRuntime
import Synchronization
import XCTest
@testable import Coral

/// The app on a fake server, for the tests of signing out: a fake transport answers every request, and mpv's events are
/// fed by hand. It has no tests itself.
@MainActor
class SignOutTestCase: XCTestCase {
    /// Notes each request's operation and answers with what the test sets.
    final class FakeServer: ClientTransport {
        private struct State { var calls: [String] = []; var status: [String: Int] = [:]; var held: Set<String> = []; var bodies: [String: String] = [:]; var paths: [String: [String]] = [:]; var sent: [Sent] = []; var rule: Rule? }
        /// A request as the server got it.
        struct Sent: Sendable { var operation: String; var path: String; var json: [String: String] }
        /// Answers a request with this code, nil for the usual one. 0: the network fails, after the server got it.
        typealias Rule = @Sendable (Sent) -> Int?
        private let state = Mutex(State())
        var calls: [String] { state.withLock { $0.calls } }
        /// The paths this operation was called with, in order.
        func paths(_ operation: String) -> [String] { state.withLock { $0.paths[operation] ?? [] } }
        /// From now on this operation gets this code.
        func answer(_ operation: String, _ status: Int, body: String = "") { state.withLock { $0.status[operation] = status; $0.bodies[operation] = body } }
        var sent: [Sent] { state.withLock { $0.sent } }
        func rule(_ rule: Rule?) { state.withLock { $0.rule = rule } }
        /// This operation is not answered until `release`.
        func hold(_ operation: String) { state.withLock { _ = $0.held.insert(operation) } }
        func release(_ operation: String) { state.withLock { _ = $0.held.remove(operation) } }

        func send(_ request: HTTPRequest, body: HTTPBody?, baseURL: URL, operationID: String) async throws -> (HTTPResponse, HTTPBody?) {
            var json: [String: String] = [:]
            if let body, let data = try? await Data(collecting: body, upTo: 1 << 20), let o = try? JSONSerialization.jsonObject(with: data) as? [String: Any] {
                json = o.mapValues { "\($0)" }
            }
            let got = Sent(operation: operationID, path: request.path ?? "", json: json)
            state.withLock { $0.calls.append(operationID); $0.paths[operationID, default: []].append(got.path); $0.sent.append(got) }
            while state.withLock({ $0.held.contains(operationID) || $0.held.contains("*") }) { try await Task.sleep(for: .milliseconds(5)) }
            let ruled = state.withLock { $0.rule }?(got)
            if ruled == 0 { throw URLError(.networkConnectionLost) }
            let (code, text) = state.withLock { (ruled ?? $0.status[operationID] ?? 204, $0.bodies[operationID] ?? "") }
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

    private static let keys = ["server", "username", "deviceId", "localSignIn", "authLog", "recentSearches"]
    private var saved: [String: Any] = [:]
    private var savedTokens: [String: String] = [:]
    var root: URL!
    var folder: URL { root.appending(path: "Downloads", directoryHint: .isDirectory) }
    var marks: UserDefaults!
    var server: FakeServer!
    var transfers: FakeTransport!
    var store: DownloadStore!
    /// The history and the lists, in the same database as in the app.
    var library: LibraryStore!
    var app: AppModel!
    var player: Player!
    var remote: RemoteControl!

    override func setUp() async throws {
        for k in Self.keys { saved[k] = UserDefaults.standard.object(forKey: k); UserDefaults.standard.removeObject(forKey: k) }
        for k in ["token", "refreshToken"] { savedTokens[k] = Keychain.get(k); Keychain.set(nil, for: k) }
        root = FileManager.default.temporaryDirectory.appending(path: "SignOutTests-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        marks = UserDefaults(suiteName: root.lastPathComponent)
        server = FakeServer()
        await launch()
    }

    /// A fresh app on the same folder, as after a relaunch. `at` runs before anything saved is loaded.
    @nonobjc func launch(running: [RunningDownload] = [], at start: () -> Void = {}) async {
        transfers = FakeTransport()
        transfers.tasks = running
        store = DownloadStore(database: root.appending(path: "Coral.sqlite"), folder: folder)
        library = LibraryStore(database: root.appending(path: "Coral.sqlite"), offline: root.appending(path: "Offline"),
                               defaults: root.lastPathComponent)
        app = AppModel(store: library, downloads: Downloads(store: store, folder: folder, transport: transfers, defaults: marks),
                       transport: server)
        player = Player(silentOutput: FakeSilentOutput())
        remote = RemoteControl(player: player)
        player.app = app; remote.app = app; app.player = player; app.remote = remote; app.reachability.remote = remote
        player.autoplay = false
        start()
        await app.catalog.restoring?.value
        await app.downloads.ready()
        try? await Task.sleep(for: .milliseconds(200))  // mpv's first events
    }

    override func tearDown() async throws {
        server.release("*")
        await app.downloads.ready()
        await library.close()
        await store.close()
        app = nil; player = nil; remote = nil
        for k in Self.keys { UserDefaults.standard.set(saved[k], forKey: k) }
        for k in ["token", "refreshToken"] { Keychain.set(savedTokens[k], for: k) }
        marks.removePersistentDomain(forName: root.lastPathComponent)
        try? FileManager.default.removeItem(at: root)
    }

    // MARK: Helpers

    static let userA = "0a000000-0000-0000-0000-00000000000a", userB = "0b000000-0000-0000-0000-00000000000b"

    func signIn(id: String = userA, name: String = "anna", token: String = "t1", at url: String = "http://one.test") throws {
        let json = """
            {"user":{"id":"\(id)","username":"\(name)","role":"User","hasPassword":true},
             "deviceId":"0d000000-0000-0000-0000-00000000000d","accessToken":"\(token)","refreshToken":"r-\(token)"}
            """
        try app.start(JSONDecoder().decode(LoginResponse.self, from: Data(json.utf8)), at: XCTUnwrap(URL(string: url)), local: false)
    }

    func play(seconds: Double = 5) {
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], from: "Test")
        hear(seconds)
    }

    func hear(_ seconds: Double) {
        player.handleForTesting(.pause(false))
        for t in stride(from: 0, through: seconds + 0.25, by: 0.25) { player.handleForTesting(.timePos(t)) }
    }

    // @nonobjc: XCTestCase gives its methods to Objective-C, which an async method with a closure can't have.
    @nonobjc func eventually(_ what: String, _ condition: () -> Bool) async {
        let end = Date().addingTimeInterval(3)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(10)) }
        let met = condition()
        XCTAssertTrue(met, what)
    }

    var log: [String] { (UserDefaults.standard.stringArray(forKey: "authLog") ?? []).map { String($0.split(separator: " ", maxSplits: 1).last ?? "") } }

    func assertPlayerEmpty() {
        XCTAssertTrue(player.queue.isEmpty)
        XCTAssertNil(player.index)
        XCTAssertNil(player.current)
        XCTAssertNil(player.publishedNowPlaying)
        XCTAssertNil(MPNowPlayingInfoCenter.default().nowPlayingInfo)
        XCTAssertTrue(player.paused)
        XCTAssertNil(player.playId)
        XCTAssertTrue(player.recommendations.isEmpty)
    }
}
