import Foundation
import HTTPTypes
import OpenAPIRuntime
import Synchronization
import XCTest
@testable import Coral

/// Task 389: `CoralAPI.run` starts on the caller's actor (`nonisolated(nonsending)`), and the generated client still
/// sends and decodes off the main thread.
@MainActor
final class CoralAPITests: XCTestCase {
    /// Answers every request with one server version and notes the thread it ran on.
    final class FakeTransport: ClientTransport {
        let onMain = Atomic<Int>(-1)

        func send(_ request: HTTPRequest, body: HTTPBody?, baseURL: URL, operationID: String) async throws -> (HTTPResponse, HTTPBody?) {
            onMain.store(pthread_main_np() != 0 ? 1 : 0, ordering: .relaxed)
            let json = #"{"version":"1.2.3","date":"2026-12-07T04:04:20.840402"}"#
            return (HTTPResponse(status: .ok, headerFields: [.contentType: "application/json"]), HTTPBody(json))
        }
    }

    func testARunFromTheMainActorSendsAndDecodesOffIt() async throws {
        let transport = FakeTransport()
        let api = CoralAPI(base: URL(string: "http://127.0.0.1:1")!, token: "t", refreshToken: nil, onTokens: { _, _ in },
                           onUnauthorized: { _ in }, transport: transport)
        var called = false
        let version = try await api.run { client in
            called = true   // The closure runs here, on the main actor: it can touch main actor state.
            return try await client.serverVersion().ok.body.json
        }
        XCTAssertTrue(called)
        XCTAssertEqual(version.version, "1.2.3")
        XCTAssertNotNil(version.date)
        XCTAssertEqual(transport.onMain.load(ordering: .relaxed), 0, "the client ran on the main thread")
    }
}
