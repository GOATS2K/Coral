import XCTest
@testable import Coral

/// Task 105: offline-first loading. What's on the phone shows at once, every server call has a time limit, and a
/// slow or failed call keeps the local content (R90).
@MainActor
final class LocalFirstTests: XCTestCase {
    private struct Boom: Error {}

    func testLocalShowsBeforeTheServerAnswers() async {
        let loader = LocalFirst<String>()
        let started = expectation(description: "remote started")
        let task = Task {
            await loader.load(local: "saved", timeout: 5) {
                started.fulfill()
                try await Task.sleep(for: .seconds(0.5))
                return "server"
            }
        }
        await fulfillment(of: [started], timeout: 2)
        XCTAssertEqual(loader.value, "saved")
        guard case .local = loader.state else { return XCTFail("expected .local, got \(loader.state)") }
        await task.value
        XCTAssertEqual(loader.value, "server")
        XCTAssertTrue(loader.loaded)
        XCTAssertFalse(loader.failedWithContent)
    }

    func testNothingLocalIsLoadingThenLoaded() async {
        let loader = LocalFirst<String>()
        let started = expectation(description: "remote started")
        let task = Task {
            await loader.load(local: nil, timeout: 5) { started.fulfill(); try await Task.sleep(for: .seconds(0.2)); return "server" }
        }
        await fulfillment(of: [started], timeout: 2)
        guard case .loading = loader.state else { return XCTFail("expected .loading, got \(loader.state)") }
        await task.value
        XCTAssertEqual(loader.value, "server")
    }

    func testSlowServerTimesOutAndKeepsLocal() async {
        let loader = LocalFirst<String>()
        let clock = ContinuousClock()
        let took = await clock.measure {
            await loader.load(local: "saved", timeout: 0.3) {
                try await Task.sleep(for: .seconds(10))
                return "server"
            }
        }
        XCTAssertLessThan(took, .seconds(2), "the time limit ends the wait")
        XCTAssertEqual(loader.value, "saved")
        XCTAssertTrue(loader.failedWithContent)
        XCTAssertNil(loader.errorMessage)
        guard case .failed(let local, let message) = loader.state else { return XCTFail("expected .failed") }
        XCTAssertEqual(local, "saved")
        XCTAssertEqual(message, APIError.timedOut.localizedDescription)
    }

    func testFailureWithNothingLocalIsAnError() async {
        let loader = LocalFirst<String>()
        await loader.load(local: nil, timeout: 5) { throw APIError.unreachable }
        XCTAssertNil(loader.value)
        XCTAssertFalse(loader.failedWithContent)
        XCTAssertEqual(loader.errorMessage, APIError.unreachable.localizedDescription)
    }

    func testRetryAfterFailureLoads() async {
        let loader = LocalFirst<String>()
        await loader.load(local: "saved", timeout: 5) { throw Boom() }
        XCTAssertTrue(loader.failedWithContent)
        await loader.load(local: "saved", timeout: 5) { "server" }
        XCTAssertEqual(loader.value, "server")
        XCTAssertTrue(loader.loaded)
    }

    func testRefreshNeverGoesBackToLoading() async {
        let loader = LocalFirst<String>()
        await loader.load(local: nil, timeout: 5) { "first" }
        let started = expectation(description: "refresh started")
        let task = Task {
            await loader.load(local: nil, timeout: 5) { started.fulfill(); try await Task.sleep(for: .seconds(0.2)); throw Boom() }
        }
        await fulfillment(of: [started], timeout: 2)
        XCTAssertEqual(loader.value, "first", "what shows stays while the server is asked again")
        await task.value
        XCTAssertEqual(loader.value, "first", "a failed refresh keeps what showed")
        XCTAssertTrue(loader.failedWithContent)
    }

    func testRetryWithNothingShowingShowsTheSpinnerAgain() async {
        let loader = LocalFirst<String>()
        await loader.load(local: nil, timeout: 5) { throw Boom() }
        XCTAssertNotNil(loader.errorMessage)
        let started = expectation(description: "retry started")
        let task = Task { await loader.load(local: nil, timeout: 5) { started.fulfill(); try await Task.sleep(for: .seconds(0.2)); return "server" } }
        await fulfillment(of: [started], timeout: 2)
        guard case .loading = loader.state else { return XCTFail("expected .loading, got \(loader.state)") }
        await task.value
        XCTAssertEqual(loader.value, "server")
    }

    func testCancelledLoadChangesNothing() async {
        let loader = LocalFirst<String>()
        let task = Task { await loader.load(local: "saved", timeout: 5) { try await Task.sleep(for: .seconds(5)); return "server" } }
        try? await Task.sleep(for: .seconds(0.1))
        task.cancel()
        await task.value
        guard case .local("saved") = loader.state else { return XCTFail("expected .local, got \(loader.state)") }
    }

    func testShowLocalWithoutTheServer() {
        let loader = LocalFirst<String>()
        loader.show(local: nil)
        guard case .loading = loader.state else { return XCTFail() }
        loader.show(local: "saved")
        XCTAssertEqual(loader.value, "saved")
    }
}

final class TimeoutTests: XCTestCase {
    func testFastOperationReturnsItsValue() async throws {
        let v = try await withTimeout(2) { 42 }
        XCTAssertEqual(v, 42)
    }

    func testSlowOperationThrowsTimedOutAndIsCancelled() async {
        let cancelled = expectation(description: "operation cancelled")
        do {
            _ = try await withTimeout(0.2) { () async throws -> Int in
                do { try await Task.sleep(for: .seconds(10)) } catch { cancelled.fulfill(); throw error }
                return 1
            }
            XCTFail("expected a timeout")
        } catch {
            XCTAssertEqual(error as? APIError, .timedOut)
        }
        await fulfillment(of: [cancelled], timeout: 2)
    }

    func testOperationErrorPassesThrough() async {
        do {
            _ = try await withTimeout(2) { () async throws -> Int in throw APIError.unreachable }
            XCTFail("expected an error")
        } catch {
            XCTAssertEqual(error as? APIError, .unreachable)
        }
    }

    func testNetworkFailuresCountTowardOffline() {
        XCTAssertNotNil(AppModel.networkFailure(APIError.timedOut))
        XCTAssertNotNil(AppModel.networkFailure(URLError(.notConnectedToInternet)))
        XCTAssertNotNil(AppModel.networkFailure(URLError(.timedOut)))
        XCTAssertNil(AppModel.networkFailure(URLError(.cancelled)), "a cancelled probe says nothing")
        XCTAssertNil(AppModel.networkFailure(APIError.server("500")))
        XCTAssertTrue(APIError.timedOut.isNetwork)
        XCTAssertTrue(APIError.unreachable.isNetwork)
        XCTAssertFalse(APIError.unauthorized.isNetwork)
    }
}

/// The fallbacks pages show before (or without) the server.
final class LocalFallbackTests: XCTestCase {
    static func track(_ n: Int, album: String = "a1", artists: [String] = ["ar1"]) -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 100, trackNumber: Int32(n), discNumber: 1,
              album: .init(id: album, name: "Album \(album)"),
              artists: artists.map { .init(id: $0, name: $0, favorited: false, role: .main) }, favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    static func item(_ scope: Downloads.Item.Scope, _ id: String, _ tracks: [Track]) -> Downloads.Item {
        Downloads.Item(scope: scope, scopeId: id, title: "Saved \(id)", kind: "Playlist", artistLine: "", artwork: nil,
                       quality: "original", jobId: "j", entries: tracks.map { .init(track: $0, container: "flac", status: "Ready") },
                       added: Date(timeIntervalSince1970: 0))
    }

    func testPlaylistFromDownloadKeepsOrderAndLength() throws {
        let tracks = [3, 1, 2].map { Self.track($0) }
        let p = try XCTUnwrap(Playlists.playlist("p1", download: Self.item(.playlist, "p1", tracks), summary: nil))
        XCTAssertEqual(p.id, "p1")
        XCTAssertEqual(p.name, "Saved p1")
        XCTAssertEqual(p.orderedTracks.map(\.id), ["t3", "t1", "t2"])
        XCTAssertEqual(p.trackCount, 3)
        XCTAssertEqual(p.durationInSeconds, 300)
        XCTAssertEqual(Set(p.tracks.map(\.id)).count, 3, "entry ids are unique")
    }

    func testNoDownloadNoPlaylist() {
        XCTAssertNil(Playlists.playlist("p1", download: nil, summary: nil))
        XCTAssertNil(Playlists.playlist("p1", download: Self.item(.playlist, "p1", []), summary: nil))
    }

    func testIndexListsOnlyFilesOnDisk() {
        let items = [Self.item(.album, "a1", [Self.track(1), Self.track(2, artists: ["ar2"])]),
                     Self.item(.playlist, "p1", [Self.track(2, artists: ["ar2"]), Self.track(3, album: "a2", artists: ["ar3"])])]
        let onDisk: Set<String> = ["t1", "t3"]
        let x = Downloads.index(items) { onDisk.contains($0.deletingPathExtension().lastPathComponent) }
        XCTAssertEqual(x.tracks.map(\.id), ["t1", "t3"])
        XCTAssertEqual(x.albums, ["a1", "a2"])
        XCTAssertEqual(x.artists, ["ar1", "ar3"], "only artists of downloaded tracks (finding 59)")
        XCTAssertEqual(Set(x.files.keys), onDisk)
    }

    func testIndexSameAsThePerCallComputation() {
        let items = (0..<20).map { i in Self.item(.album, "a\(i)", (0..<10).map { Self.track(i * 10 + $0, album: "a\(i)", artists: ["ar\($0)"]) }) }
        let x = Downloads.index(items) { _ in true }
        // The old OfflineLibrary.tracks / downloadedArtistIds, rebuilt on every call.
        var seen = Set<String>()
        let old = items.flatMap(\.entries).map(\.track).filter { seen.insert($0.id).inserted }
        XCTAssertEqual(x.tracks.map(\.id), old.map(\.id))
        XCTAssertEqual(x.artists, Set(old.flatMap { $0.artists.map(\.id) }))
    }

    /// The Airplane Mode freeze: 2,000 artists asked against 2,000 downloaded tracks is one index build and 2,000
    /// set lookups, not 2,000 rebuilds.
    func testArtistLookupsAgainstALargeLibraryAreFast() {
        let items = (0..<200).map { i in Self.item(.album, "a\(i)", (0..<10).map { Self.track(i * 10 + $0, album: "a\(i)", artists: ["ar\(i * 10 + $0)"]) }) }
        let artists = (0..<2000).map { "ar\($0 * 2)" }
        measure {
            let x = Downloads.index(items) { _ in true }
            XCTAssertEqual(artists.filter { x.artists.contains($0) }.count, 1000)
        }
    }
}
