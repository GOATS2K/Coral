import Foundation

// Play on: the server's playback hub at /hubs/playback (docs/plans/remote-control-api.md, draft 4). The types mirror
// Coral.Dto/RemoteControl/RemoteControlDtos.cs; the hub sends camelCase JSON with string enums and lowercase Guids.

/// The messages the server sends.
enum HubMessage: String, CaseIterable {
    case DevicesChanged, StateChanged, QueueChanged, ExecuteCommand, TakeOver, Stop, TransferFailed, Problem
}

enum HubDeviceKind: String, Codable { case Phone, Tablet, Desktop, Web }
enum HubRepeat: String, Codable { case Off, All, One }
enum HubContextKind: String, Codable {
    case None, Album, Playlist, Artist, Search, Tracks, Favorites, Discography, Other

    /// A kind this app doesn't know yet (a newer server's, e.g. Radio) reads as Other, so the hub message still decodes.
    init(from decoder: any Decoder) throws {
        self = Self(rawValue: try decoder.singleValueContainer().decode(String.self)) ?? .Other
    }
}
enum HubCommandKind: String, Codable, CaseIterable {
    case Play, Pause, Next, Previous, Seek, JumpTo, PlayTracks, PlayNext, AddToQueue, Remove, Move, PlayInterlude
    case SetShuffle, SetRepeat, SetAutoplay, SetVolume
}
enum HubProblemReason: String, Codable { case NotDownloaded, UnsupportedFormat, NotFound, NeedsUserGesture, Other }
enum HubTransferFailure: String, Codable { case Timeout, Declined, NeedsUserGesture, DeviceOffline }

struct PlaybackDevice: Codable, Identifiable, Equatable {
    let id: String
    let name: String
    let kind: HubDeviceKind
    let isOnline: Bool
    let isActive: Bool
    let canPlay: Bool
    let supportsVolume: Bool
    let lastActiveAt: Date?
}

struct HubContext: Codable, Equatable {
    var kind: HubContextKind
    var id: String?
    var name: String?
}

/// A queue entry as the player reports it: ids only.
struct HubItemReport: Codable {
    let itemId: String
    let trackId: String
    var auto = false
    var playlistId: String?
    /// The track it was recommended from (More like this, autoplay), so every device can rate it.
    var seedTrackId: String?
}

extension HubItemReport {
    /// A queue item as reported. A More like this tap goes out as not auto, as the web reports its own taps: the other
    /// apps take the rating source from `auto`, so it stays MoreLikeThis there and Autoplay is only autoplay's.
    init(_ item: QueueItem) {
        self.init(itemId: item.id.hub, trackId: item.track.id, auto: item.auto && !item.picked, playlistId: item.playlist,
                  seedTrackId: item.seedTrackId)
    }
}

/// A queue entry with the track, as the server sends it.
struct HubItem: Codable {
    let itemId: String
    let trackId: String
    let auto: Bool
    let playlistId: String?
    let track: Track?
    var seedTrackId: String? = nil
}

struct HubQueue: Codable {
    let queueRevision: Int64
    let items: [HubItem]
}

struct HubStateReport: Codable {
    let currentItemId: String?
    let interlude: HubItemReport?
    let isPlaying: Bool
    let positionMs: Int
    let shuffle: Bool
    let unshuffledOrder: [String]?
    let `repeat`: HubRepeat
    let autoplay: Bool
    let volume: Double?
    let context: HubContext?
    /// The TakeOver's transferId, sent until this device is the active player: the server answers Stop if that
    /// transfer already failed (timed out while this iPhone was asleep). Nil means playback started here.
    var transferId: String?
}

struct HubState: Codable {
    let revision: Int64
    let activeDeviceId: String?
    let queueRevision: Int64
    let currentItemId: String?
    let interlude: HubItem?
    let isPlaying: Bool
    let positionMs: Int
    let updatedAt: Date
    let serverTime: Date
    let shuffle: Bool
    let unshuffledOrder: [String]?
    let `repeat`: HubRepeat
    let autoplay: Bool
    let volume: Double?
    let context: HubContext?
}

struct HubSnapshot: Codable {
    let devices: [PlaybackDevice]
    let state: HubState
    let queue: HubQueue
}

struct HubCommand: Codable {
    let kind: HubCommandKind
    var positionMs: Int?
    var itemId: String?
    var afterItemId: String?
    var itemIds: [String]?
    var trackIds: [String]?
    var startIndex: Int?
    var context: HubContext?
    var on: Bool?
    var `repeat`: HubRepeat?
    var volume: Double?
    /// Filled in by the server on the way to the player, in trackIds order (unknown ids left out).
    var tracks: [Track]?
}

struct HubTakeOver: Codable {
    let state: HubState
    let queue: HubQueue
    let play: Bool
    let transferId: String?
}

struct HubTransferFailed: Codable {
    let deviceId: String
    let reason: HubTransferFailure
    let transferId: String?
}

struct HubProblem: Codable {
    let deviceId: String
    let trackId: String?
    let reason: HubProblemReason
    let message: String?
}

struct HubError: LocalizedError {
    let message: String
    /// The call never reached the hub (not connected, or the connection dropped). False: the hub answered with an error.
    var lostConnection = false
    var errorDescription: String? { message }
}

/// A SignalR client for one of the server's hubs: the JSON hub protocol over one WebSocket, signed in with the access
/// token in the query string (as the contract asks of native clients). It skips negotiation, which ASP.NET Core
/// allows for WebSocket-only clients. Reconnects on its own (0, 2, 5, then every 10 s) until stopped.
/// Not final: the tests of `RemoteControl.leave()` record its calls.
@MainActor
class HubClient {
    /// A server-to-client call: the method name and its arguments, each still JSON.
    var onMessage: ((String, [Data]) -> Void)?
    /// Text from the server that is no hub message.
    var onUnreadable: ((String) -> Void)?
    var onConnected: (() -> Void)?
    var onDisconnected: (() -> Void)?

    private let name: String
    private let url: () async -> URL?
    private var socket: URLSessionWebSocketTask?
    private var running: Task<Void, Never>?
    private var pending: [String: CheckedContinuation<Data, Error>] = [:]
    private var nextId = 0
    private(set) var lastHeard = Date()
    private(set) var connected = false
    /// Heard from the server recently (it pings every 15 s). False right after the app was suspended.
    var fresh: Bool { connected && Date().timeIntervalSince(lastHeard) < 20 }

    private static let separator: Character = "\u{1e}"
    /// Seconds the connection and handshake may take before this attempt gives up (then the usual backoff).
    static let handshakeTimeout: Double = 10
    static let decoder: JSONDecoder = {
        let d = JSONDecoder()
        d.dateDecodingStrategy = .custom { decoder in
            let s = try decoder.singleValueContainer().decode(String.self)
            guard let date = HubDates.parse(s) else {
                throw DecodingError.dataCorrupted(.init(codingPath: decoder.codingPath, debugDescription: "Bad date \(s)"))
            }
            return date
        }
        return d
    }()
    private static let encoder = JSONEncoder()

    /// `url` gives the hub's WebSocket URL with a current access token, or nil when signed out.
    /// `name` is for the log.
    init(_ name: String = "playback hub", url: @escaping () async -> URL?) {
        self.name = name
        self.url = url
    }

    func start() {
        guard running == nil else { return }
        running = Task { [weak self] in
            var attempt = 0
            while !Task.isCancelled {
                guard let self else { return }
                if await self.connectOnce() { attempt = 0 }
                guard !Task.isCancelled else { return }
                let delays: [Double] = [0, 2, 5]
                let wait = attempt < delays.count ? delays[attempt] : 10
                attempt += 1
                try? await Task.sleep(for: .seconds(wait))
            }
        }
    }

    func stop() {
        running?.cancel()
        running = nil
        socket?.cancel(with: .normalClosure, reason: nil)
        socket = nil
        dropped()
    }

    /// The network went away: the socket's interface is gone, so drop it now and keep retrying.
    func restart() {
        stop()
        start()
    }

    /// The app came back to the foreground: a suspended socket is gone, so try again now rather than after the backoff.
    func nudge() {
        guard running != nil, !connected else { return }
        running?.cancel()
        running = nil
        start()
    }

    /// Calls a hub method and returns its result as JSON ("null" for none). Throws the hub's error message.
    @discardableResult
    func invoke(_ target: String, _ args: any Encodable...) async throws -> Data {
        guard connected, let socket else { throw HubError(message: "Not connected", lostConnection: true) }
        nextId += 1
        let id = String(nextId)
        let encoded = try args.map { String(decoding: try Self.encoder.encode($0), as: UTF8.self) }
        let target = String(decoding: try Self.encoder.encode(target), as: UTF8.self)
        let message = #"{"type":1,"invocationId":"\#(id)","target":\#(target),"arguments":[\#(encoded.joined(separator: ","))]}"#
        return try await withCheckedThrowingContinuation { c in
            pending[id] = c
            // @Sendable: URLSession calls this on its own queue, never on the main actor.
            socket.send(.string(message + String(Self.separator))) { @Sendable [weak self] error in
                guard let error else { return }
                Task { @MainActor in self?.pending.removeValue(forKey: id)?.resume(throwing: error) }
            }
        }
    }

    // MARK: Connection

    /// One connection, from the handshake until it drops. True if the handshake succeeded.
    private func connectOnce() async -> Bool {
        guard let url = await url() else { return false }
        let socket = URLSession.shared.webSocketTask(with: url)
        self.socket = socket
        socket.resume()
        // The handshake gets 10 s: on a dead or trickling link send/receive could otherwise wait a long time before
        // the backoff tries again. Cancelling the socket ends the waiting receive with an error.
        let handshakeLimit = Task { [weak self] in
            try? await Task.sleep(for: .seconds(Self.handshakeTimeout))
            guard !Task.isCancelled, let self, self.socket === socket, !self.connected else { return }
            Log.hub.error("\(self.name, privacy: .public): no handshake after \(Int(Self.handshakeTimeout), privacy: .public) s")
            socket.cancel(with: .goingAway, reason: nil)
        }
        defer { handshakeLimit.cancel() }
        do {
            try await socket.send(.string(#"{"protocol":"json","version":1}"# + String(Self.separator)))
            // The handshake answer is "{}", or {"error": ...}; hub messages may follow in the same frame.
            var buffer = try await text(socket.receive())
            while !buffer.contains(Self.separator) { buffer += try await text(socket.receive()) }
            let parts = buffer.split(separator: Self.separator, omittingEmptySubsequences: true)
            if let first = parts.first, let obj = try? JSONSerialization.jsonObject(with: Data(first.utf8)) as? [String: Any],
               let error = obj["error"] as? String {
                throw HubError(message: error)
            }
            connected = true
            lastHeard = Date()
            Log.hub.info("\(self.name, privacy: .public) connected")
            onConnected?()
            for p in parts.dropFirst() { handle(String(p)) }
            let pinging = Task { [weak self] in await self?.ping(socket) }
            defer { pinging.cancel() }
            while !Task.isCancelled {
                let frame = try await text(socket.receive())
                lastHeard = Date()
                for p in frame.split(separator: Self.separator, omittingEmptySubsequences: true) { handle(String(p)) }
            }
        } catch {
            Log.hub.error("\(self.name, privacy: .public): \(error.localizedDescription, privacy: .public)")
        }
        let wasConnected = connected
        socket.cancel(with: .goingAway, reason: nil)
        if self.socket === socket { self.socket = nil }
        dropped()
        return wasConnected
    }

    private func dropped() {
        let calls = pending
        pending = [:]
        for c in calls.values { c.resume(throwing: HubError(message: "Disconnected", lostConnection: true)) }
        guard connected else { return }
        connected = false
        onDisconnected?()
    }

    /// Keeps the connection alive (the server expects something every 30 s) and notices a silent one: the server
    /// pings every 15 s, so 30 s of nothing means it's gone.
    private func ping(_ socket: URLSessionWebSocketTask) async {
        while !Task.isCancelled {
            try? await Task.sleep(for: .seconds(15))
            guard !Task.isCancelled else { return }
            if Date().timeIntervalSince(lastHeard) > 30 {
                Log.hub.info("\(self.name, privacy: .public): nothing heard for 30 s")
                socket.cancel(with: .goingAway, reason: nil)
                return
            }
            socket.send(.string(#"{"type":6}"# + String(Self.separator))) { @Sendable _ in }
        }
    }

    private func text(_ m: URLSessionWebSocketTask.Message) throws -> String {
        switch m {
        case .string(let s): return s
        case .data(let d): return String(decoding: d, as: UTF8.self)
        @unknown default: throw HubError(message: "Unknown frame")
        }
    }

    fileprivate func handle(_ json: String) {
        guard let obj = try? JSONSerialization.jsonObject(with: Data(json.utf8)) as? [String: Any], let type = obj["type"] as? Int else {
            onUnreadable?(json)
            return
        }
        switch type {
        case 1: // invocation
            guard let target = obj["target"] as? String else {
                onUnreadable?(json)
                return
            }
            let args = (obj["arguments"] as? [Any] ?? []).compactMap { try? JSONSerialization.data(withJSONObject: $0, options: .fragmentsAllowed) }
            onMessage?(target, args)
        case 3: // completion
            guard let id = obj["invocationId"] as? String, let c = pending.removeValue(forKey: id) else { return }
            if let error = obj["error"] as? String { return c.resume(throwing: HubError(message: error)) }
            let result = obj["result"].flatMap { try? JSONSerialization.data(withJSONObject: $0, options: .fragmentsAllowed) }
            c.resume(returning: result ?? Data("null".utf8))
        case 7: // close
            if let error = obj["error"] as? String { Log.hub.error("\(self.name, privacy: .public) closed: \(error, privacy: .public)") }
            socket?.cancel(with: .normalClosure, reason: nil)
        default: // 6 ping
            break
        }
    }
}

#if DEBUG
extension HubClient {
    /// Tests: text as the socket gives it.
    func receiveForTesting(_ json: String) { handle(json) }
}
#endif

/// The hub writes DateTimeOffsets with up to seven fractional digits and an offset ("…T10:00:00.1234567+00:00").
enum HubDates {
    static func parse(_ s: String) -> Date? {
        var t = s
        // Three fractional digits at most, which ISO8601FormatStyle reads.
        if let r = t.range(of: #"\.\d+"#, options: .regularExpression) {
            let digits = t[r].dropFirst()
            t.replaceSubrange(r, with: "." + digits.prefix(3).padding(toLength: 3, withPad: "0", startingAt: 0))
        }
        if !t.hasSuffix("Z"), t.range(of: #"[+-]\d\d:\d\d$"#, options: .regularExpression) == nil { t += "Z" }
        if let d = try? Date.ISO8601FormatStyle(includingFractionalSeconds: true).parse(t) { return d }
        return try? Date.ISO8601FormatStyle().parse(t)
    }
}
