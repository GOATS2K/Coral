import Observation
import Synchronization
import XCTest
@testable import Coral

/// Task 385: Home's Favourites ranking is made when a play changes it, with no sort over the artists, and gives what
/// the old per-render filter and sort gave. A play that changes nothing on Home writes nothing Home reads.
@MainActor
final class ListeningTests: XCTestCase {
    /// A to Z as AppModel sorts them, with names under # and a case tie.
    private let artists: [LibraryArtist] = ["Burial", "Calibre", "2Pac", "山下達郎", "OutKast", "Alix Perez", "burial b", "Émile", "!!!"]
        .enumerated().map { LibraryArtist(id: "a\($0.offset)", name: $0.element, albums: []) }
        .sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }

    private func track(_ n: Int, album: String, artists ids: [String]) -> Track {
        TrackListTests.track("t\(n)", "Song \(n)", artists: []).with(album: album, artists: ids)
    }

    // The code HomePage.favourites ran on every render before task 385 (before the prefix of 20).
    private func old(_ pool: [LibraryArtist], _ plays: [String: Int]) -> [String] {
        pool.filter { plays[$0.id] != nil }.sorted { plays[$0.id]! > plays[$1.id]! }.map(\.id)
    }

    func testRankingMatchesTheOldCodeAfterManyPlays() {
        let l = Listening(store: nil)
        l.update(artists: artists)
        var rng = SystemRandomNumberGenerator()
        // Ids not in the library (a guest on a compilation) count but never rank.
        let ids = artists.map(\.id) + ["not-in-library"]
        for n in 0..<400 {
            let credits = (0..<Int.random(in: 1...3, using: &rng)).map { _ in ids.randomElement(using: &rng)! }
            l.remember(track(n, album: "al\(n % 7)", artists: credits), at: Double(n))
            XCTAssertEqual(l.rankedArtists, old(artists, l.history.artists), "after play \(n)")
        }
        XCTAssertFalse(l.rankedArtists.contains("not-in-library"))
    }

    func testTiesKeepTheAToZOrder() {
        let l = Listening(store: nil)
        l.update(artists: artists)
        let byName = Dictionary(uniqueKeysWithValues: artists.map { ($0.name, $0.id) })
        for name in ["山下達郎", "Burial", "!!!", "2Pac", "burial b", "Émile"] {
            l.remember(track(0, album: "x", artists: [byName[name]!]))
        }
        XCTAssertEqual(l.rankedArtists, old(artists, l.history.artists))
        l.remember(track(1, album: "x", artists: [byName["Émile"]!]))
        XCTAssertEqual(l.rankedArtists.first, byName["Émile"])
    }

    func testANewArtistListRanksAgain() {
        let l = Listening(store: nil)
        l.update(artists: artists)
        for a in artists.prefix(4) { l.remember(track(0, album: "x", artists: [a.id])) }
        let fewer = Array(artists.dropFirst(2))
        l.update(artists: fewer)
        XCTAssertEqual(l.rankedArtists, old(fewer, l.history.artists))
    }

    func testAPlayThatChangesNothingWritesNothingHomeReads() {
        let l = Listening(store: nil)
        l.update(artists: artists)
        let top = artists[0].id
        l.remember(track(0, album: "al1", artists: [top]))
        XCTAssertEqual(l.lastAlbum, "al1")
        // The same album, by the artist already first: Home reads nothing new.
        let changed = Flag()
        withObservationTracking { _ = l.rankedArtists; _ = l.lastAlbum } onChange: { changed.set() }
        l.remember(track(1, album: "al1", artists: [top]))
        XCTAssertFalse(changed.value, "Home would redraw")
        // A new album changes New to you.
        withObservationTracking { _ = l.lastAlbum } onChange: { changed.set() }
        l.remember(track(2, album: "al2", artists: [top]))
        XCTAssertTrue(changed.value)
        XCTAssertEqual(l.history.albumPlayed["al2"] != nil, true)
    }

    /// The history moved from AppModel to Listening: what the phone saved loads as before, under the same key, and a
    /// play saves it again.
    func testTheSavedHistoryLoadsAsBefore() throws {
        let store = try XCTUnwrap(UserDefaults(suiteName: "app.coral.ios.tests.listening"))
        store.removePersistentDomain(forName: "app.coral.ios.tests.listening")
        defer { store.removePersistentDomain(forName: "app.coral.ios.tests.listening") }
        // As an older version saved it: counts keyed by UUID (carried over lowercased), no songs or album times.
        // (JSONEncoder writes a [UUID: Int] as a flat list of keys and values.)
        let old = "{\"albums\":[\"0F8A7B2C-1D3E-4F50-8A6B-7C8D9E0F1A2B\",3],\"artists\":[\"6C1D2E3F-4A5B-4C6D-8E7F-901A2B3C4D5E\",5],"
            + "\"lastAlbum\":\"0F8A7B2C-1D3E-4F50-8A6B-7C8D9E0F1A2B\"}"
        store.set(Data(old.utf8), forKey: "history")
        let artist = "6c1d2e3f-4a5b-4c6d-8e7f-901a2b3c4d5e", album = "0f8a7b2c-1d3e-4f50-8a6b-7c8d9e0f1a2b"

        let l = Listening(store: store)
        XCTAssertEqual(l.history.albums, [album: 3])
        XCTAssertEqual(l.history.artists, [artist: 5])
        XCTAssertEqual(l.lastAlbum, album)
        l.update(artists: [LibraryArtist(id: artist, name: "Burial", albums: []), LibraryArtist(id: "b", name: "Calibre", albums: [])])
        XCTAssertEqual(l.rankedArtists, [artist])

        // A play saves; the next launch reads it back.
        l.remember(track(1, album: "al2", artists: ["b"]), at: 42)
        let again = Listening(store: store)
        XCTAssertEqual(again.history.artists, [artist: 5, "b": 1])
        XCTAssertEqual(again.history.albumPlayed, ["al2": 42])
        XCTAssertEqual(again.history.songs, ["t1": 1])
        XCTAssertEqual(again.lastAlbum, "al2")

        // What is saved decodes as History.
        XCTAssertEqual(try JSONDecoder().decode(History.self, from: XCTUnwrap(store.data(forKey: "history"))).artists, again.history.artists)
        XCTAssertNil(Listening(store: nil).lastAlbum, "a history with no store starts empty")
    }
}

/// Set from an observation's change handler.
private final class Flag: Sendable {
    private let atomic = Atomic(false)
    var value: Bool { atomic.load(ordering: .relaxed) }
    func set() { atomic.store(true, ordering: .relaxed) }
}

private extension Track {
    func with(album: String, artists ids: [String]) -> Track {
        var t = self
        t.album = .init(id: album, name: album)
        t.artists = ids.map { .init(id: $0, name: $0, favorited: false, role: .main) }
        return t
    }
}
