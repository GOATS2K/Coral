import XCTest
@testable import Coral

/// Play and Shuffle for a label, a genre, a year and the compilations.
@MainActor
final class GroupPlayTests: TracksTestCase {
    private var ids: [String] { player.queue.map(\.track.id) }

    private func group(_ key: GroupKey, _ albums: [Album]) -> AlbumGroup { LibraryFacets.build(albums, thisYear: 2026).group(key, name: "")! }
    private var label: AlbumGroup { group(.label("h"), [LibraryFacetsTests.album("x", label: "h")]) }

    private func start(_ g: AlbumGroup, oldestFirst: Bool = false, shuffled: Bool = false) async {
        app.groupPlay.start(g, oldestFirst: oldestFirst, shuffled: shuffled, player: player)
        await app.groupPlay.running?.value
    }

    private static func track(_ id: String, album: String, sort: Int32 = 0, seconds: Int32 = 200, genre: String = "Hip Hop") -> Track {
        var t = TrackListTests.track(id, id)
        t.album.id = album; t.sortIndex = sort; t.durationInSeconds = seconds
        t.genres = [.init(id: genre, name: genre)]
        return t
    }

    func testPlayIsOneRequestInThePagesOrder() async {
        server.setCount(3)
        player.shuffle = true
        await start(label, oldestFirst: true)
        XCTAssertEqual(ids, ["t0", "t1", "t2"])
        XCTAssertFalse(player.shuffle)
        XCTAssertEqual(player.context, .group(.label("h")))
        XCTAssertEqual(server.groups.count, 1)
        for part in ["labelId=h", "order=Oldest", "shuffle=false", "limit=500"] { XCTAssertTrue(server.groups[0].contains(part), server.groups[0]) }
        await start(group(.year(1999), [LibraryFacetsTests.album("x", year: 1999)]), shuffled: true)
        for part in ["year=1999", "shuffle=true"] { XCTAssertTrue(server.groups[1].contains(part), server.groups[1]) }
    }

    func testANewIdIsFoundByNameAndTriedOnce() async {
        server.setGone("labelId=h&")
        var moved = LibraryFacetsTests.album("x", label: "new")
        moved.label?.name = "Label h"
        server.setAlbums([moved])
        await start(label)
        XCTAssertEqual(server.groups.count, 2)
        XCTAssertEqual(player.context, .group(.label("new")))
    }

    func testAGoneLabelSaysSoAndKeepsTheQueue() async {
        server.setGone("labelId=h&")
        server.setAlbums([LibraryFacetsTests.album("x")])
        await start(label)
        XCTAssertEqual(server.groups.count, 1)
        XCTAssertEqual(app.nav.queueNotice?.text, "Can’t play. Try again.")
        XCTAssertTrue(ids.isEmpty)
    }

    func testAnAnswerAfterSignOutPlaysNothing() async {
        server.hold("GroupTracks")
        app.groupPlay.start(label, shuffled: false, player: player)
        await eventually("no request") { [self] in server.calls.contains { $0.operation == "GroupTracks" } }
        app.sessionEnded()
        server.release("GroupTracks")
        await app.groupPlay.running?.value
        XCTAssertTrue(ids.isEmpty)
        XCTAssertNil(app.nav.queueNotice)
    }

    func testOfflinePlaysTheDownloadedTracksInThePagesOrder() async {
        download([Self.track("b2", album: "b", sort: 2), Self.track("a1", album: "a"), Self.track("b1", album: "b", sort: 1), Self.track("other", album: "z")])
        await goOffline()
        let g = group(.label("h"), [LibraryFacetsTests.album("a", year: 2001, label: "h"), LibraryFacetsTests.album("b", year: 2010, label: "h")])
        await start(g)
        XCTAssertEqual(ids, ["b1", "b2", "a1"])
        await start(g, oldestFirst: true)
        XCTAssertEqual(ids, ["a1", "b1", "b2"])
        XCTAssertTrue(server.groups.isEmpty)
    }

    func testOfflineGenreAndShuffleRules() {
        var album = LibraryFacetsTests.album("a")
        album.genres = [.init(id: "g", name: "Hip Hop")]
        let g = group(.genre("g"), [album])
        let tracks = [Self.track("1", album: "a"), Self.track("2", album: "a", genre: "hip-hop"), Self.track("3", album: "a", genre: "Dub"),
                      Self.track("long", album: "a", seconds: 1_201), Self.track("hidden", album: "a")]
        func play(_ t: [Track], shuffled: Bool) -> [String] {
            GroupPlay.downloaded(g, t, oldestFirst: false, shuffled: shuffled, hidden: ["hidden"]).map(\.id)
        }
        XCTAssertEqual(play(tracks, shuffled: false), ["1", "2", "hidden", "long"])
        XCTAssertEqual(Set(play(tracks, shuffled: true)), ["1", "2"])
        XCTAssertEqual(play([tracks[3]], shuffled: true), ["long"], "a group of mixes only still plays")
    }

    func testGenreKeyIsTheServers() {
        XCTAssertEqual(GroupPlay.genreKey(" Hip-Hop "), GroupPlay.genreKey("hip hop"))
        XCTAssertNotEqual(GroupPlay.genreKey("Drum & Bass"), GroupPlay.genreKey("Drum and Bass"))
        XCTAssertNotEqual(GroupPlay.genreKey("กี"), GroupPlay.genreKey("กา"))
        XCTAssertEqual(GroupPlay.genreKey("กี").unicodeScalars.count, 2, "a combining mark counts")
        XCTAssertEqual(GroupPlay.genreKey("?"), "?")
    }

    func testTheHubGetsTheNameOnly() {
        XCTAssertEqual(Player.hubContext(.group(.year(1999)), source: "1999", playlist: nil), HubContext(kind: .Other, name: "1999"))
    }
}
