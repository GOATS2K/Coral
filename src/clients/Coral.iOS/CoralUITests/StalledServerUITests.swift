import Network
import Synchronization
import XCTest

/// Task 105: a server that accepts connections and never answers (a poor network, a dropped Tailscale link).
/// Before, every request waited out a 15 s idle limit (and had no total limit), and the app needed two failed
/// probes to go offline: 30 s and more of spinners. Now the probe gives up after 4 s, so the app shows Offline
/// within a few seconds. Needs no Coral server: the test runs its own silent listener.
@MainActor
final class StalledServerUITests: XCTestCase {
    /// Accepts every connection and holds it open, sending nothing.
    private final class SilentServer: Sendable {
        let listener: NWListener
        private let held = Mutex<[NWConnection]>([])
        private let waiting = Mutex<CheckedContinuation<UInt16, Error>?>(nil)
        private let queue = DispatchQueue(label: "silent-server")
        /// Connections accepted so far (the app reached this server and got no answer).
        var accepted: Int { held.withLock { $0.count } }

        init() throws {
            let params = NWParameters.tcp
            params.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: .any)
            listener = try NWListener(using: params)
            listener.newConnectionHandler = { [weak self] c in
                guard let self else { return }
                self.held.withLock { $0.append(c) }
                c.start(queue: self.queue)
            }
        }

        func start() async throws -> UInt16 {
            try await withCheckedThrowingContinuation { (c: CheckedContinuation<UInt16, Error>) in
                waiting.withLock { $0 = c }
                listener.stateUpdateHandler = { [weak self, listener] state in
                    switch state {
                    case .ready: self?.resume(.success(listener.port?.rawValue ?? 0))
                    case .failed(let e): self?.resume(.failure(e))
                    default: break
                    }
                }
                listener.start(queue: queue)
            }
        }

        /// Ends `start` once: later state changes find no continuation.
        private func resume(_ result: Result<UInt16, Error>) {
            waiting.withLock { w in defer { w = nil }; return w }?.resume(with: result)
        }

        func stop() { listener.cancel(); held.withLock { $0 }.forEach { $0.cancel() } }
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
