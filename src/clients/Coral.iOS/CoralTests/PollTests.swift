import XCTest
@testable import Coral

/// Settings pages' Poll: 2 s while something runs, 10 s otherwise, and wake() loads at once.
@MainActor
final class PollTests: XCTestCase {
    /// A wait that only ends when Poll ends it (wake, or the task's cancellation).
    private static let forever: @Sendable (Duration) async -> Void = { _ in try? await Task.sleep(for: .seconds(3600)) }

    func testWakeEndsAnIdleWaitAndLoadsAtOnce() async {
        let poll = Poll(sleep: Self.forever)
        var loads = 0
        var busy = false
        let first = expectation(description: "first load")
        let second = expectation(description: "load after wake")
        let task = Task {
            await poll.run(busy: { busy }) {
                loads += 1
                if loads == 1 { first.fulfill() }
                if loads == 2 { second.fulfill() }
            }
        }
        await fulfillment(of: [first], timeout: 2)
        // Add folder: the server queued a scan, the page wakes the poll.
        busy = true
        poll.wake()
        await fulfillment(of: [second], timeout: 2)
        task.cancel()
    }

    func testWaitsTwoSecondsWhileBusyAndTenOtherwise() async {
        var asked: [Duration] = []
        let three = expectation(description: "three waits")
        let poll = Poll(sleep: { d in
            await MainActor.run {
                asked.append(d)
                if asked.count == 3 { three.fulfill() }
            }
        })
        var loads = 0
        let task = Task { await poll.run(busy: { loads >= 2 }) { loads += 1 } }
        await fulfillment(of: [three], timeout: 2)
        task.cancel()
        XCTAssertEqual(Array(asked.prefix(3)), [.seconds(10), .seconds(2), .seconds(2)])
    }

    func testWakeDuringALoadLoadsAgain() async {
        let poll = Poll(sleep: Self.forever)
        var loads = 0
        let second = expectation(description: "second load")
        let task = Task {
            await poll.run(busy: { false }) {
                loads += 1
                // The page woke it while this load was on its way: that answer may be from before the change.
                if loads == 1 { poll.wake() }
                if loads == 2 { second.fulfill() }
            }
        }
        await fulfillment(of: [second], timeout: 2)
        task.cancel()
    }

    /// wake() cancels the wait's timer, and a cancelled sleep returns at once. That old timer must not end the next
    /// wait, or a load that doesn't suspend (no server) would loop with no pause.
    func testAnEndedWaitsTimerDoesNotEndTheNextWait() async throws {
        let poll = Poll()
        var loads = 0
        let first = expectation(description: "first load")
        let task = Task {
            await poll.run(busy: { false }) {
                loads += 1
                if loads == 1 { first.fulfill() }
            }
        }
        await fulfillment(of: [first], timeout: 2)
        poll.wake()
        try await Task.sleep(for: .milliseconds(500))
        task.cancel()
        XCTAssertEqual(loads, 2, "the next 10 s wait ended early")
    }

    func testCancelEndsTheWait() async {
        let poll = Poll(sleep: Self.forever)
        let loaded = expectation(description: "loaded")
        let task = Task { await poll.run(busy: { false }) { loaded.fulfill() } }
        await fulfillment(of: [loaded], timeout: 2)
        task.cancel()
        let ended = expectation(description: "run ended")
        Task { await task.value; ended.fulfill() }
        await fulfillment(of: [ended], timeout: 2)
    }
}
