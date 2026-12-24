import Foundation
import Network

/// A server between Coral and the test server that holds file downloads until the test lets them go. A download then
/// takes as long as the test needs, whatever the album's size, its quality and the server's saved conversions.
/// Everything else goes straight through (byte for byte, so the hub's WebSocket works too).
///
/// It runs in the test runner, which stays alive while Coral is closed.
// @unchecked Sendable: every var is read and written only on `queue`.
final class HeldDownloads: @unchecked Sendable {
    /// The address to give Coral as its server.
    let url: URL
    private let host: NWEndpoint.Host
    private let port: NWEndpoint.Port
    private let listener: NWListener
    private let queue = DispatchQueue(label: "HeldDownloads")
    /// How many different tracks may download now. The others wait.
    private var allowed: Int
    private var started: Set<String> = []
    private var waiting: [(track: String, go: () -> Void)] = []

    /// `free`: how many tracks download before the test calls `releaseAll()`. `port`: nil for any free port.
    init(to server: URL, free: Int, port ownPort: UInt16? = nil) throws {
        guard server.scheme == "http", let name = server.host(), let to = NWEndpoint.Port(rawValue: UInt16(server.port ?? 80)) else {
            throw URLError(.unsupportedURL)
        }
        host = .init(name); port = to; allowed = free
        let options = NWParameters.tcp
        options.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: ownPort.flatMap(NWEndpoint.Port.init) ?? .any)
        options.allowLocalEndpointReuse = true
        listener = try NWListener(using: options)
        let ready = DispatchSemaphore(value: 0)
        listener.stateUpdateHandler = { state in
            switch state {
            case .ready, .failed: ready.signal()
            default: break
            }
        }
        // Set before the start; the real handler needs self.
        listener.newConnectionHandler = { $0.cancel() }
        listener.start(queue: queue)
        _ = ready.wait(timeout: .now() + 10)
        guard let bound = listener.port?.rawValue, bound != 0, let own = URL(string: "http://127.0.0.1:\(bound)") else {
            throw URLError(.cannotConnectToHost)
        }
        url = own
        listener.newConnectionHandler = { [weak self] c in self?.accept(c) }
    }

    /// Lets every held download go, and the ones that come.
    func releaseAll() {
        queue.sync {
            allowed = .max
            let go = waiting
            waiting = []
            for w in go { started.insert(w.track); w.go() }
        }
    }

    /// Holds every download that starts from now on, also of a track that downloaded before.
    func holdAll() { queue.sync { allowed = 0; started = [] } }

    func stop() { listener.cancel() }

    // MARK: Connections (on `queue`)

    private func accept(_ client: NWConnection) {
        client.start(queue: queue)
        head(of: client, so: Data())
    }

    /// Reads the connection's first request, up to the end of its headers. A file's request asks the server to close
    /// the connection after it, so the next file comes on a new connection and is looked at too.
    private func head(of client: NWConnection, so far: Data) {
        client.receive(minimumIncompleteLength: 1, maximumLength: 65536) { [weak self] data, _, done, error in
            guard let self, let data, error == nil else { return client.cancel() }
            let all = far + data
            guard let end = all.range(of: Data("\r\n\r\n".utf8)) else {
                return done ? client.cancel() : self.head(of: client, so: all)
            }
            var lines = String(decoding: all[..<end.lowerBound], as: UTF8.self).components(separatedBy: "\r\n")
            guard let track = Self.track(lines[0]) else { return self.connect(client, sending: all) }
            lines.removeAll { $0.lowercased().hasPrefix("connection:") }
            let request = Data((lines + ["Connection: close"]).joined(separator: "\r\n").utf8) + all[end.lowerBound...]
            let go = { self.connect(client, sending: request) }
            if self.started.contains(track) || self.started.count < self.allowed {
                self.started.insert(track)
                go()
            } else {
                self.waiting.append((track, go))
            }
        }
    }

    /// The track of "GET /api/stream/tracks/<id>/file?…", else nil.
    static func track(_ requestLine: String) -> String? {
        guard let path = requestLine.split(separator: " ").dropFirst().first?.split(separator: "?").first else { return nil }
        let parts = path.split(separator: "/")
        guard parts.count == 5, parts.starts(with: ["api", "stream", "tracks"]), parts[4] == "file" else { return nil }
        return String(parts[3])
    }

    private func connect(_ client: NWConnection, sending first: Data) {
        let server = NWConnection(host: host, port: port, using: .tcp)
        server.start(queue: queue)
        server.send(content: first, completion: .contentProcessed { _ in })
        pump(client, to: server)
        pump(server, to: client)
    }

    private func pump(_ from: NWConnection, to: NWConnection) {
        from.receive(minimumIncompleteLength: 1, maximumLength: 1 << 20) { [weak self] data, _, done, error in
            let ended = done || error != nil
            to.send(content: data, contentContext: ended ? .finalMessage : .defaultMessage, isComplete: ended || data != nil,
                    completion: .contentProcessed { [weak self] failed in
                guard let self, !ended, failed == nil else {
                    from.cancel(); to.cancel()
                    return
                }
                self.pump(from, to: to)
            })
        }
    }
}
