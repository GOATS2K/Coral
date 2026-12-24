import XCTest
@testable import Coral

/// Task 105: offline-first loading. What's on the phone shows at once, every server call has a time limit, and a
/// slow or failed call keeps the local content.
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
              sortIndex: Int32(n - 1), album: .init(id: album, name: "Album \(album)"),
              artists: artists.map { .init(id: $0, name: $0, favorited: false, role: .main) }, genres: [], favorited: false,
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
        let x = Downloads.index(items) { t, _ in onDisk.contains(t) }
        XCTAssertEqual(x.tracks.map(\.id), ["t1", "t3"])
        XCTAssertEqual(x.albums, ["a1", "a2"])
        XCTAssertEqual(x.artists, ["ar1", "ar3"], "only artists of downloaded tracks")
        XCTAssertEqual(Set(x.containers.keys), onDisk)
    }

    func testIndexSameAsThePerCallComputation() {
        let items = (0..<20).map { i in Self.item(.album, "a\(i)", (0..<10).map { Self.track(i * 10 + $0, album: "a\(i)", artists: ["ar\($0)"]) }) }
        let x = Downloads.index(items) { _, _ in true }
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
            let x = Downloads.index(items) { _, _ in true }
            XCTAssertEqual(artists.filter { x.artists.contains($0) }.count, 1000)
        }
    }
}

/// Going offline from failed loads, and coming back.
@MainActor
final class OfflineStateTests: XCTestCase {
    func testTwoFailuresInARowMakeOffline() {
        var f = FailureCount()
        XCTAssertFalse(f.fail(), "one dropped request isn't offline")
        XCTAssertTrue(f.fail())
        f.reset()
        XCTAssertFalse(f.fail(), "a success starts the count again")
    }

    func testFailedFirstLoadsCountTowardOffline() {
        let app = AppModel(store: nil)
        XCTAssertFalse(app.offline)
        app.countRequestFailure()
        XCTAssertFalse(app.offline, "one failed load isn't offline")
        app.countRequestFailure()
        XCTAssertTrue(app.offline, "two failed loads in a row are")
        app.reachable()
        XCTAssertFalse(app.offline, "an answer brings it back online")
    }

    func testNetworkPathReturningBumpsNetworkReturned() async {
        let app = AppModel(store: nil)
        let before = app.networkReturned
        await app.networkPath(up: false, mobile: false)
        await app.networkPath(up: true, mobile: false)
        XCTAssertEqual(app.networkReturned, before + 1, "pages in a failed state retry once")
        await app.networkPath(up: true, mobile: false)
        XCTAssertEqual(app.networkReturned, before + 1, "a path update without a loss is not a return")
    }
}

/// The album page's details before (or without) the server.
final class AlbumFallbackTests: XCTestCase {
    private let album = Album(id: "a1", name: "Album a1", artists: [.init(id: "ar1", name: "ar1", favorited: false)],
                              releaseYear: 2021, createdAt: Date(timeIntervalSince1970: 0), favorited: false)

    func testSavedDetailsWin() throws {
        let saved = try XCTUnwrap(OfflineLibrary.detail(saved: nil, album: album, local: [LocalFallbackTests.track(1)]))
        let d = OfflineLibrary.detail(saved: saved, album: album, local: [LocalFallbackTests.track(2)])
        XCTAssertEqual(d?.tracks.map(\.id), ["t1"])
    }

    /// Details saved before the app read release dates, with the library refreshed since.
    func testDetailsSavedWithoutADateGetTheLibrarys() throws {
        let saved = try XCTUnwrap(OfflineLibrary.detail(saved: nil, album: album, local: [LocalFallbackTests.track(1)]))
        XCTAssertNil(saved.releaseDate)
        var dated = album
        dated.releaseDate = "2021-05-14"
        XCTAssertEqual(OfflineLibrary.detail(saved: saved, album: dated, local: [])?.releaseDate, "2021-05-14")
        XCTAssertEqual(OfflineLibrary.detail(saved: nil, album: dated, local: [LocalFallbackTests.track(1)])?.album.releaseDate, "2021-05-14")
        var own = saved
        own.releaseDate = "2021-05"
        XCTAssertEqual(OfflineLibrary.detail(saved: own, album: dated, local: [])?.releaseDate, "2021-05", "its own date stays")
    }

    func testBuiltFromTheAlbumAndItsDownloadedTracks() throws {
        let d = try XCTUnwrap(OfflineLibrary.detail(saved: nil, album: album, local: [1, 2].map { LocalFallbackTests.track($0) }))
        XCTAssertEqual(d.id, "a1")
        XCTAssertEqual(d.name, "Album a1")
        XCTAssertEqual(d.releaseYear, 2021)
        XCTAssertEqual(d.tracks.map(\.id), ["t1", "t2"])
    }

    func testNothingWithoutDownloadsOrAlbum() {
        XCTAssertNil(OfflineLibrary.detail(saved: nil, album: album, local: []))
        XCTAssertNil(OfflineLibrary.detail(saved: nil, album: nil, local: [LocalFallbackTests.track(1)]))
    }
}

/// The cached index follows the downloads (Downloads rebuilds it whenever `items` or `onDisk` change).
final class IndexChangeTests: XCTestCase {
    func testAddingAndRemovingADownloadChangesTheArtists() {
        let first = LocalFallbackTests.item(.album, "a1", [LocalFallbackTests.track(1, artists: ["ar1"])])
        let added = LocalFallbackTests.item(.album, "a2", [LocalFallbackTests.track(2, album: "a2", artists: ["ar2"])])
        XCTAssertEqual(Downloads.index([first]) { _, _ in true }.artists, ["ar1"])
        XCTAssertEqual(Downloads.index([first, added]) { _, _ in true }.artists, ["ar1", "ar2"], "added")
        XCTAssertEqual(Downloads.index([added]) { _, _ in true }.artists, ["ar2"], "removed")
    }

    func testAFileLandingAddsItsTrack() {
        let item = LocalFallbackTests.item(.album, "a1", [LocalFallbackTests.track(1), LocalFallbackTests.track(2, artists: ["ar2"])])
        var onDisk: Set<String> = ["t1"]
        XCTAssertEqual(Downloads.index([item]) { t, _ in onDisk.contains(t) }.tracks.map(\.id), ["t1"])
        onDisk.insert("t2")
        let x = Downloads.index([item]) { t, _ in onDisk.contains(t) }
        XCTAssertEqual(x.tracks.map(\.id), ["t1", "t2"])
        XCTAssertTrue(x.artists.contains("ar2"))
    }
}

/// Each transfer outside the API client has an idle limit; whole files have no total limit.
final class NetworkLimitsTests: XCTestCase {
    func testPrefetchHasAnIdleLimitAndNoTotal() {
        let c = NetworkLimits.prefetch.configuration
        XCTAssertEqual(c.timeoutIntervalForRequest, 15)
        XCTAssertEqual(c.timeoutIntervalForResource, URLSessionConfiguration.default.timeoutIntervalForResource,
                       "a large lossless track on a slow link can take minutes")
    }

    /// Downloads run on the background session: 2 at once, a total of 24 h (the links' life), and the 90 s idle
    /// limit kept by Downloads (the session doesn't apply it).
    @MainActor
    func testDownloadsWaitOutATranscode() {
        let c = DownloadSession.shared.configuration
        XCTAssertEqual(c.identifier, DownloadSession.identifier)
        XCTAssertEqual(c.httpMaximumConnectionsPerHost, 2)
        XCTAssertEqual(c.timeoutIntervalForResource, 24 * 3600)
        XCTAssertTrue(c.sessionSendsLaunchEvents)
        XCTAssertFalse(c.isDiscretionary)
        XCTAssertEqual(Downloads.idleLimit, 90)
    }

    func testSmallTransfersHaveATotal() {
        XCTAssertEqual(NetworkLimits.shared.configuration.timeoutIntervalForRequest, 15)
        XCTAssertEqual(NetworkLimits.shared.configuration.timeoutIntervalForResource, 60)
    }
}
