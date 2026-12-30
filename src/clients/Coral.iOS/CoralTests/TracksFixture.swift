import HTTPTypes
import OpenAPIRuntime
import Synchronization
import XCTest
@testable import Coral

/// A server with `count` tracks, in the page's order ("Track 0000", …): answers trackPage and shuffle by their query.
final class TracksServer: ClientTransport {
    struct Call: Equatable { var operation: String; var find: String?; var sort: String?; var offset: Int?; var limit: Int? }
    private struct State { var calls: [Call] = []; var count: Int; var held: Set<String> = []; var failing: Set<String> = []; var hidden: [String] = []; var albums: [Album]?; var groups: [String] = []; var gone: String?; var mixes: [Track] = []; var allMixes: [Track] = []; var mixError: Int?; var tracklists: [Mix] = []; var hiddenTracklists: [Mix] = []; var suggested: [String] = []; var refused: [String: Int] = [:] }
    private let state: Mutex<State>
    init(count: Int) { state = Mutex(State(count: count)) }

    var calls: [Call] { state.withLock { $0.calls } }
    /// The calls for music: pages, the count and Shuffle.
    var tracksCalls: [Call] { calls.filter { ["TrackPage", "Shuffle"].contains($0.operation) } }
    func setCount(_ n: Int) { state.withLock { $0.count = n } }
    /// The library's albums (none: the list fails).
    func setAlbums(_ all: [Album]) { state.withLock { $0.albums = all } }
    /// The queries for a label, genre, year or the compilations.
    var groups: [String] { state.withLock { $0.groups } }
    /// The server has no label or genre with this id any more.
    func setGone(_ id: String?) { state.withLock { $0.gone = id } }
    /// The tracks in Mixes, longest first.
    func setMixes(_ all: [Track]) { state.withLock { $0.mixes = all; $0.allMixes = all } }
    /// An older server's answer to the calls for Mixes.
    func setMixError(_ status: Int?) { state.withLock { $0.mixError = status } }
    /// The mixes with a tracklist.
    func setTracklists(_ all: [Mix]) { state.withLock { $0.tracklists = all } }
    var tracklists: [Mix] { state.withLock { $0.tracklists } }
    /// The long tracks it offers a tracklist for, and the tracklists that come when they are made.
    func setSuggested(_ ids: [String], making: [Mix] = []) { state.withLock { $0.suggested = ids; $0.hiddenTracklists = making } }
    /// From now on this operation answers with this status (nil: as before).
    func refuse(_ operation: String, _ status: Int?) { state.withLock { $0.refused[operation] = status } }
    func setHidden(_ ids: [String]) { state.withLock { $0.hidden = ids } }
    func hold(_ operation: String) { state.withLock { _ = $0.held.insert(operation) } }
    func release(_ operation: String) { state.withLock { _ = $0.held.remove(operation) } }
    /// From now on this operation has no network.
    func fail(_ operation: String, _ on: Bool = true) { state.withLock { if on { $0.failing.insert(operation) } else { $0.failing.remove(operation) } } }

    static func track(_ i: Int) -> Track { TrackListTests.track("t\(i)", String(format: "Track %04d", i)) }

    func send(_ request: HTTPRequest, body: HTTPBody?, baseURL: URL, operationID: String) async throws -> (HTTPResponse, HTTPBody?) {
        let items = URLComponents(string: request.path ?? "")?.queryItems ?? []
        func value(_ name: String) -> String? { items.first { $0.name == name }?.value }
        let call = Call(operation: operationID, find: value("find"), sort: value("sort"), offset: value("offset").flatMap { Int($0) }, limit: value("limit").flatMap { Int($0) })
        state.withLock { $0.calls.append(call) }
        // What the server read when the call came in: a held answer is an old one.
        let now = state.withLock { $0 }
        while state.withLock({ $0.held.contains(operationID) }) { try await Task.sleep(for: .milliseconds(5)) }
        if now.failing.contains(operationID) { throw URLError(.cannotConnectToHost) }
        if let status = now.refused[operationID] {
            return (HTTPResponse(status: .init(code: status), headerFields: [.contentType: "application/json"]), HTTPBody(#"{"error":"No."}"#))
        }
        let all = (0..<now.count).map(Self.track).filter { t in call.find.map { t.title.contains($0) } ?? true }
        let data: Data
        switch operationID {
        case "TrackPage":
            let from = min(call.offset ?? 0, all.count), to = min(from + (call.limit ?? 200), all.count)
            data = try JSONEncoder().encode(Components.Schemas.TrackPageDto(total: Int32(all.count), tracks: Array(all[from..<to])))
        case "TrackIds":
            data = try JSONEncoder().encode(all.map(\.id).reversed() as [String])
        case "Shuffle":
            data = try JSONEncoder().encode(Array(all.shuffled().prefix(call.limit ?? 500)))
        case "GroupTracks":
            state.withLock { $0.groups.append(request.path ?? "") }
            if let gone = now.gone, request.path?.contains(gone) == true {
                return (HTTPResponse(status: .notFound, headerFields: [.contentType: "application/json"]), HTTPBody(#"{"error":"Label not found."}"#))
            }
            data = try JSONEncoder().encode(all)
        case "AllAlbums" where now.albums != nil:
            // As the generated client reads dates.
            let encoder = JSONEncoder()
            encoder.dateEncodingStrategy = .iso8601
            data = try encoder.encode(now.albums)
        case "Mixes":
            data = try JSONEncoder().encode(Components.Schemas.MixListDto(mixes: now.tracklists.map { m in
                .init(trackId: m.track.id, state: m.state, progress: m.state == .searching ? .init(percent: 45, found: 12) : nil)
            }, suggested: now.suggested, inMixes: []))
        case "Mix", "SaveTunes":
            let id = request.path?.split(separator: "/").first { $0.hasPrefix("m") && $0 != "mixes" }.map(String.init)
            let update = if let body { try await JSONDecoder().decode(Components.Schemas.MixTunesUpdateDto.self, from: Data(collecting: body, upTo: 1 << 20)) } else { Components.Schemas.MixTunesUpdateDto?.none }
            let (mix, status) = state.withLock { s -> (Mix?, Int) in
                guard let i = s.tracklists.firstIndex(where: { $0.track.id == id }) else { return (nil, 404) }
                if let update {
                    if update.revision != s.tracklists[i].revision { return (nil, 409) }
                    for (k, t) in update.tunes.enumerated() {
                        let line = s.tracklists[i].tunes[k]
                        s.tracklists[i].tunes[k].maybe = t.maybe
                        s.tracklists[i].tunes[k].title = t.title
                        s.tracklists[i].tunes[k].track = (line.matches + [line.track].compactMap { $0 }).first { $0.id == t.trackId }
                    }
                    s.tracklists[i].edited = update.edited
                    s.tracklists[i].revision += 1
                }
                return (s.tracklists[i], 200)
            }
            guard let mix else {
                return (HTTPResponse(status: .init(code: status), headerFields: [.contentType: "application/json"]), HTTPBody(#"{"error":"No."}"#))
            }
            let encoder = JSONEncoder()
            encoder.dateEncodingStrategy = .iso8601
            data = try encoder.encode(mix)
        case "MakeTracklists":
            let ids = if let body { try await JSONDecoder().decode([String].self, from: Data(collecting: body, upTo: 1 << 20)) } else { [String]() }
            state.withLock { s in
                s.tracklists += s.hiddenTracklists.filter { ids.contains($0.track.id) }
                s.hiddenTracklists.removeAll { ids.contains($0.track.id) }
                s.suggested.removeAll { ids.contains($0) }
            }
            return (HTTPResponse(status: .accepted), nil)
        case "RemoveTracklist", "OfferAgain":
            let id = request.path?.split(separator: "/").first { $0.hasPrefix("m") && $0 != "mixes" }.map(String.init) ?? ""
            state.withLock { s in
                if operationID == "OfferAgain" { s.suggested.append(id); return }
                s.suggested.removeAll { $0 == id }
                s.hiddenTracklists += s.tracklists.filter { $0.track.id == id }
                s.tracklists.removeAll { $0.track.id == id }
            }
            return (HTTPResponse(status: .noContent), nil)
        case "FindTracksAgain":
            return (HTTPResponse(status: .accepted), nil)
        case "MixTracks", "MarkMixes":
            if let error = now.mixError { return (HTTPResponse(status: .init(code: error), headerFields: [.contentType: "application/json"]), HTTPBody(#"{"error":"No."}"#)) }
            if let body {
                let mark = try await JSONDecoder().decode(Components.Schemas.MixMarkDto.self, from: Data(collecting: body, upTo: 1 << 20))
                let more = state.withLock { s in
                    let asked = s.allMixes.filter { mark.trackIds.contains($0.id) }
                    s.mixes = s.allMixes.filter { t in asked.contains(t) ? mark.isMix : s.mixes.contains(t) }
                    return mark.isMix ? [] : s.mixes.filter { t in asked.contains { $0.album.id == t.album.id } }.map(\.id)
                }
                data = try JSONEncoder().encode(Components.Schemas.MixMarkedDto(changed: mark.trackIds, more: more))
            } else {
                // `now` is from when the call came in. 2 a page, so the phone has to ask on.
                let from = min(call.offset ?? 0, now.mixes.count)
                let rows = now.mixes[from..<min(from + 2, now.mixes.count)].map { t in
                    Components.Schemas.TrackDto(id: t.id, title: t.title, durationInSeconds: t.durationInSeconds, trackNumber: 1, discNumber: 1, sortIndex: 0,
                                                artists: t.artists, album: .init(id: t.album.id, name: t.album.name, artists: [], _type: .album, releaseYear: 0,
                                                                                 createdAt: .distantPast, favorited: false),
                                                genres: [], favorited: false, format: t.format)
                }
                let encoder = JSONEncoder()
                encoder.dateEncodingStrategy = .iso8601
                data = try encoder.encode(Components.Schemas.MixPageDto(total: Int32(now.mixes.count), tracks: rows))
            }
        case "ExcludedTracks":
            let entries = try now.hidden.map { id in
                let track = try JSONEncoder().encode(TrackListTests.track(id, id))
                return #"{"excludedAt":"2026-01-01T00:00:00Z","track":"# + String(decoding: track, as: UTF8.self) + "}"
            }
            data = Data(("[" + entries.joined(separator: ",") + "]").utf8)
        case "ExcludeTrack", "IncludeTrack":
            return (HTTPResponse(status: .ok), nil)
        default:
            return (HTTPResponse(status: .noContent), nil)
        }
        return (HTTPResponse(status: .ok, headerFields: [.contentType: "application/json"]), HTTPBody(data))
    }
}

/// The app signed in to a `TracksServer`, with a player and no real network, files or audio.
@MainActor
class TracksTestCase: XCTestCase {
    private static let keys = ["server", "username", "deviceId", "localSignIn", "authLog"]
    private var saved: [String: Any] = [:]
    private var savedTokens: [String: String] = [:]
    private var root: URL!
    var server: TracksServer!
    var app: AppModel!
    var player: Player!

    override func setUp() async throws {
        for k in Self.keys { saved[k] = UserDefaults.standard.object(forKey: k) }
        for k in ["token", "refreshToken"] { savedTokens[k] = Keychain.get(k); Keychain.set(nil, for: k) }
        UserDefaults.standard.removeObject(forKey: "server")
        server = TracksServer(count: 1_000)
        root = FileManager.default.temporaryDirectory.appending(path: "TracksTests-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        app = AppModel(store: nil, downloads: Downloads(store: nil, folder: root, transport: FakeTransport(),
                                                        defaults: UserDefaults(suiteName: root.lastPathComponent)!),
                       transport: server)
        player = Player(silentOutput: FakeSilentOutput())
        player.app = app; app.player = player
        player.autoplay = false
        try signIn()
    }

    override func tearDown() async throws {
        for o in ["TrackPage", "Shuffle", "GroupTracks", "MixTracks", "Mix", "SaveTunes", "Mixes", "MakeTracklists"] { server.release(o) }
        if app.api != nil { app.sessionEnded() }
        app = nil; player = nil
        UserDefaults.standard.removePersistentDomain(forName: root.lastPathComponent)
        try? FileManager.default.removeItem(at: root)
        for k in Self.keys { UserDefaults.standard.set(saved[k], forKey: k) }
        for k in ["token", "refreshToken"] { Keychain.set(savedTokens[k], for: k) }
    }

    func signIn(token: String = "t1") throws {
        let json = """
            {"user":{"id":"0a000000-0000-0000-0000-00000000000a","username":"anna","role":"User","hasPassword":true},
             "deviceId":"0d000000-0000-0000-0000-00000000000d","accessToken":"\(token)","refreshToken":"r-\(token)"}
            """
        try app.start(JSONDecoder().decode(LoginResponse.self, from: Data(json.utf8)), at: XCTUnwrap(URL(string: "http://one.test")), local: false)
    }

    /// These tracks are on the phone.
    func download(_ tracks: [Track]) {
        let item = LocalFallbackTests.item(.playlist, "p1", tracks)
        app.downloads.design(items: [item], onDisk: Set(tracks.map(\.id)), downloading: nil, transfer: nil)
    }

    /// The phone loses its network. A late answer from before can't bring the app back online.
    func goOffline() async {
        for o in ["TrackPage", "Shuffle", "GroupTracks", "GetStatus"] { server.fail(o) }
        await app.networkPath(up: false, mobile: false)
        XCTAssertTrue(app.offline)
    }

    /// The network is back, and the server answers.
    func goOnline() async {
        for o in ["TrackPage", "Shuffle", "GroupTracks", "GetStatus"] { server.fail(o, false) }
        await app.networkPath(up: true, mobile: false)
        XCTAssertFalse(app.offline)
    }

    func eventually(_ what: String, _ condition: @escaping () -> Bool) async {
        let end = Date().addingTimeInterval(5)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(5)) }
        let ok = condition()
        XCTAssertTrue(ok, what)
    }
}
