import XCTest
@testable import Coral

/// Go to artist in every track menu lists the credited artists: main first, then guests, then remixers, each once,
/// never Various Artists.
final class CreditedArtistsTests: XCTestCase {
    private func artist(_ id: String, _ role: ArtistRole, _ name: String? = nil) -> TrackArtist {
        TrackArtist(id: id, name: name ?? id, favorited: false, role: role)
    }

    func testMainThenGuestsThenRemixersOnceEach() {
        let t = Track(id: "t", title: "T", durationInSeconds: 1, trackNumber: 1, discNumber: 1, sortIndex: 0,
                      album: .init(id: "a", name: "A"),
                      artists: [artist("x", .remixer), artist("g", .guest), artist("m", .main), artist("va", .main, variousArtists),
                                artist("x", .main)],
                      genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000))
        XCTAssertEqual(t.creditedArtists.map(\.id), ["m", "x", "g"])
    }
}
