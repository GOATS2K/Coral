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
        let l = Listening(saved: false)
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
        let l = Listening(saved: false)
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
        let l = Listening(saved: false)
        l.update(artists: artists)
        for a in artists.prefix(4) { l.remember(track(0, album: "x", artists: [a.id])) }
        let fewer = Array(artists.dropFirst(2))
        l.update(artists: fewer)
        XCTAssertEqual(l.rankedArtists, old(fewer, l.history.artists))
    }

    func testAPlayThatChangesNothingWritesNothingHomeReads() {
        let l = Listening(saved: false)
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
