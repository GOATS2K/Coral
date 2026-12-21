import Network
import XCTest

/// Task 105: a server that accepts connections and never answers (a poor network, a dropped Tailscale link).
/// Before, every request waited out a 15 s idle limit (and had no total limit), and the app needed two failed
/// probes to go offline: 30 s and more of spinners. Now the probe gives up after 4 s, so the app shows Offline
/// within a few seconds. Needs no Coral server: the test runs its own silent listener.
@MainActor
final class StalledServerUITests: XCTestCase {
    /// Accepts every connection and holds it open, sending nothing.
    // @unchecked Sendable: `held` is read and written on `queue` only (the listener's handlers run there, `accepted`
    // reads through `queue.sync`); `listener` and `queue` are set once in init.
    private final class SilentServer: @unchecked Sendable {
        let listener: NWListener
        private var held: [NWConnection] = []
        private let queue = DispatchQueue(label: "silent-server")
        /// Connections accepted so far (the app reached this server and got no answer).
        var accepted: Int { queue.sync { held.count } }

        init() throws {
            let params = NWParameters.tcp
            params.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: .any)
            listener = try NWListener(using: params)
            listener.newConnectionHandler = { [weak self] c in
                guard let self else { return }
                self.held.append(c)
                c.start(queue: self.queue)
            }
        }

        func start() async throws -> UInt16 {
            try await withCheckedThrowingContinuation { (c: CheckedContinuation<UInt16, Error>) in
                // The handler runs on `queue` only, so `waiting` needs no lock.
                nonisolated(unsafe) var waiting: CheckedContinuation<UInt16, Error>? = c
                listener.stateUpdateHandler = { [listener] state in
                    switch state {
                    case .ready: waiting?.resume(returning: listener.port?.rawValue ?? 0); waiting = nil
                    case .failed(let e): waiting?.resume(throwing: e); waiting = nil
                    default: break
                    }
                }
                listener.start(queue: queue)
            }
        }

        func stop() { listener.cancel(); held.forEach { $0.cancel() } }
    }

    func testStalledServerShowsOfflineWithinSeconds() async throws {
        let server = try SilentServer()
        let port = try await server.start()
        defer { server.stop() }
        let app = XCUIApplication()
        app.launchArguments = ["-uitest-reset"]
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = "http://127.0.0.1:\(port)"
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = "stalled"
        if let ao = ProcessInfo.processInfo.environment["CORAL_TEST_MPV_AO"] { app.launchEnvironment["MPV_AO"] = ao }
        app.launch()
        let started = Date()
        let offline = app.buttons["Offline"].firstMatch.appears(within: 20)
        let took = Date().timeIntervalSince(started)
        let shot = XCTAttachment(screenshot: XCUIScreen.main.screenshot())
        shot.name = "stalled-server-offline"
        shot.lifetime = .keepAlways
        add(shot)
        app.terminate()
        XCTAssertGreaterThan(server.accepted, 0, "the app never reached the silent server")
        XCTAssertTrue(offline, "no Offline pill after 20 s against a server that never answers")
        // Two 4 s probes, 2 s apart, plus launch: well under the old 30 s and more.
        XCTAssertLessThan(took, 15, "took \(took) s to go offline")
        print("stalled server: offline after \(String(format: "%.1f", took)) s, \(server.accepted) connections held")
    }
}
