import XCTest
@testable import Coral

/// The server restarts while this iPhone controls music on another device: the music goes on there.
@MainActor
final class ServerRestartTests: XCTestCase {
    /// A hub that records its calls and answers Register with `snapshot`.
    private final class Hub: PlaybackHub {
        var calls: [(target: String, args: [any Encodable])] = []
        var snapshot = Data()
        override var fresh: Bool { true }
        override func invoke(_ target: String, _ args: any Encodable...) async throws -> Data {
            calls.append((target, args))
            return target == "Register" ? snapshot : Data("null".utf8)
        }
        var commands: [HubCommand] { calls.compactMap { $0.args.first as? HubCommand } }
    }

    private var hub: Hub!
    private var remote: RemoteControl!
    /// What waits for its time to pass.
    private var timers: [@MainActor () -> Void] = []

    /// Studio Mac plays track 2 at 61 s, then the hub drops and answers again with nothing playing.
    private func reconnect(revision: Int64, items: [HubItem]) async throws {
        let parts = RemoteFixture.make()
        remote = parts.remote
        remote.commandSent = nil
        remote.resumeTimer = { [weak self] _, action in self?.timers.append(action) }
        remote.stateChanged(RemoteFixture.state(revision: 50, current: 1))
        hub = Hub { nil }
        remote.connectedForTesting(hub)
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        hub.snapshot = try encoder.encode(HubSnapshot(
            devices: [RemoteFixture.studio], state: RemoteFixture.state(revision: revision, active: nil, current: nil, playing: false, positionMs: 0),
            queue: HubQueue(queueRevision: 0, items: items)))
        remote.hubDroppedForTesting()
        timers.forEach { $0() }
        XCTAssertEqual(remote.banner?.title, "Can’t reach your Coral server")
        timers = []
        hub.onConnected?()
        try await wait("not registered") { self.remote.connected }
    }

    private func wait(_ what: String, _ condition: () -> Bool) async throws {
        let end = Date().addingTimeInterval(3)
        while !condition(), Date() < end { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(condition(), what)
    }

    func testTheMusicGoesOnWhereItPlayed() async throws {
        try await reconnect(revision: 0, items: [])
        timers.forEach { $0() }
        try await wait("the music didn't go on") { self.hub.commands.contains { $0.kind == .Seek } }
        XCTAssertEqual(hub.calls.first { $0.target == "Transfer" }?.args.first as? String, "studio")
        let play = hub.commands.first { $0.kind == .PlayTracks }
        XCTAssertEqual(play?.trackIds, ["t1", "t2", "t3"])
        XCTAssertEqual(play?.startIndex, 1)
        XCTAssertEqual(Double(hub.commands.first { $0.kind == .Seek }?.positionMs ?? 0), 61_000, accuracy: 3_000)
    }

    /// The server didn't restart: Studio Mac's music ended while this iPhone was away. Nothing starts by itself there.
    func testMusicThatEndedStaysEnded() async throws {
        try await reconnect(revision: 51, items: RemoteFixture.queue.items)
        timers.forEach { $0() }
        XCTAssertNil(remote.lost)
        XCTAssertFalse(hub.calls.contains { $0.target == "Transfer" })
    }
}
