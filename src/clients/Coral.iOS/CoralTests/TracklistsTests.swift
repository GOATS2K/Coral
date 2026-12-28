import XCTest
@testable import Coral

/// The tracklists against a server that has one mix, and what the player and the lock screen show of it.
@MainActor
final class TracklistsTests: TracksTestCase {
    private let id = "mix1"
    private var mix: Mix!
    private var tracklists: Tracklists { app.tracklists }
    /// The calls for tracklists. The player's own calls (the music's link, the play) can come at any time.
    private var asked: Int { server.calls.count { ["Mixes", "Mix"].contains($0.operation) } }
    private var tunes: [MixTune] { tracklists.mixes[id]?.tunes ?? [] }

    override func setUp() async throws {
        try await super.setUp()
        let two = MixDesign.track("two", "Two", artwork: .init(small: "s", medium: "m", original: "o", colors: []))
        mix = MixDesign.mix(of: MixDesign.track(id, "Summer Mix", seconds: 3_600), tunes: [
            MixDesign.tune(0, "One", by: "Anile"), MixDesign.tune(100, track: two, maybe: true, matches: [two]),
            MixDesign.tune(200, "Three", by: "Break", maybe: true), MixDesign.tune(300),
        ])
        server.setTracklists([mix])
    }

    private func playMix(at position: Double = 0) {
        player.play(tracks: [Track(mix.track)], position: position, from: "Test")
    }

    // MARK: Loading

    func testTheListAndTheTracklist() async {
        XCTAssertFalse(tracklists.has(id))
        await tracklists.loadList()
        XCTAssertTrue(tracklists.has(id))
        XCTAssertNil(tracklists.mixes[id], "only loaded when it is needed")
        await tracklists.load(id)
        XCTAssertEqual(tunes.map(\.name), ["One", "Two", "Three", "ID - ID"])
        XCTAssertEqual(tracklists.mixes[id]?.known, 1)
        XCTAssertEqual(tracklists.mixes[id]?.maybe, 2)
        // Removed on another device.
        server.setTracklists([])
        await tracklists.loadList()
        XCTAssertFalse(tracklists.has(id))
    }

    /// The mix shows on its page before its tracklist is there, and goes when it is removed from Mixes.
    func testTheMixItselfComesFromMixes() async {
        XCTAssertNil(tracklists.track(id))
        app.mixes.design([Track(mix.track)])
        XCTAssertEqual(tracklists.track(id)?.title, "Summer Mix")
        XCTAssertNil(tracklists.track("other"))
        app.mixes.design([])
        XCTAssertNil(tracklists.track(id))
    }

    func testAnOlderServerHasNone() async {
        await tracklists.load(id)
        server.refuse("Mixes", 404)
        await tracklists.loadList()
        XCTAssertFalse(tracklists.has(id))
    }

    func testAFailedLoadKeepsTheSavedOne() async {
        await tracklists.loadList()
        server.fail("Mix")
        await tracklists.load(id)
        XCTAssertNotNil(tracklists.errors[id])
        server.fail("Mix", false)
        await tracklists.load(id)
        XCTAssertNil(tracklists.errors[id])
        server.fail("Mix"); server.fail("Mixes")
        await tracklists.load(id)
        await tracklists.loadList()
        XCTAssertEqual(tunes.count, 4)
        XCTAssertTrue(tracklists.has(id))
    }

    func testADownloadedMixGetsItsTracklist() async {
        download([Track(mix.track)])
        await tracklists.loadList()
        XCTAssertEqual(tunes.count, 4)
    }

    func testASearchTellsItsProgress() async {
        mix.state = .searching
        server.setTracklists([mix])
        await tracklists.load(id)
        await tracklists.loadList()
        XCTAssertEqual(tracklists.mixes[id]?.working, true)
        XCTAssertEqual(tracklists.listed[id]?.progress?.found, 12)
    }

    func testASignOutDropsALateAnswer() async {
        server.hold("Mix")
        let calls = server.calls.count
        let load = Task { await tracklists.load(id) }
        await eventually("asked") { self.server.calls.count > calls }
        app.sessionEnded()
        server.release("Mix")
        await load.value
        XCTAssertTrue(tracklists.mixes.isEmpty)
        XCTAssertTrue(tracklists.errors.isEmpty)
    }

    // MARK: A Maybe that is right

    func testConfirmingTwoAtOnce() async {
        await tracklists.load(id)
        tracklists.confirm(tunes[1].id, in: id)
        tracklists.confirm(tunes[2].id, in: id)
        XCTAssertEqual(tunes.map(\.maybe), [false, false, false, false], "at once")
        await eventually("both saved") { self.server.tracklists[0].revision == 3 && self.tracklists.mixes[self.id]?.revision == 3 }
        XCTAssertEqual(server.tracklists[0].tunes.map(\.maybe), [false, false, false, false])
        XCTAssertNil(app.nav.queueNotice)
    }

    /// "Three" is as an imported line: known by name only, with no matches.
    func testAMaybeWithoutMatchesIsConfirmedFromThePlayer() async throws {
        await tracklists.load(id)
        playMix(at: 200)
        XCTAssertEqual(player.showing?.maybe, true)
        tracklists.confirm(try XCTUnwrap(player.showing?.confirms), in: id)
        XCTAssertEqual(player.showing?.maybe, false)
        await eventually("saved") { self.server.tracklists[0].revision == 2 }
        XCTAssertFalse(server.tracklists[0].tunes[2].maybe)
    }

    func testATracklistThatChangedLoadsAgain() async {
        await tracklists.load(id)
        mix.revision = 7
        mix.tunes[0].title = "Another"
        server.setTracklists([mix])
        tracklists.confirm(tunes[1].id, in: id)
        await eventually("the notice") { self.app.nav.queueNotice?.text == "The tracklist changed. Try again." }
        await eventually("loaded") { self.tunes.first?.name == "Another" }
        XCTAssertTrue(tunes[1].maybe)
    }

    func testAFailedSaveGoesBack() async {
        await tracklists.load(id)
        server.refuse("SaveTunes", 500)
        tracklists.confirm(tunes[1].id, in: id)
        await eventually("the notice") { self.app.nav.queueNotice?.text == "Couldn’t save the tracklist. Try again." }
        XCTAssertTrue(tunes[1].maybe)
    }

    func testOfflineNothingIsSent() async {
        await tracklists.load(id)
        await goOffline()
        tracklists.confirm(tunes[1].id, in: id)
        XCTAssertEqual(app.nav.toast?.detail, "You can change tracklists when you’re back online.")
        XCTAssertTrue(tunes[1].maybe)
        XCTAssertFalse(server.calls.contains { $0.operation == "SaveTunes" })
    }

    // MARK: The player and the lock screen

    func testThePlayingMixGetsItsTracklist() async {
        await tracklists.loadList()
        playMix(at: 100)
        XCTAssertNil(player.playingMix)
        await eventually("loaded") { self.player.playingMix != nil }
        XCTAssertEqual(player.showing?.heading, "Two")
        XCTAssertEqual(player.showing?.mix, "Summer Mix")
        XCTAssertEqual(player.showing?.confirms, tunes[1].id)
        tracklists.confirm(tunes[1].id, in: id)
        XCTAssertEqual(player.showing?.maybe, false)
        XCTAssertEqual(player.playingFrom, "Summer Mix")
    }

    /// The search ends while the mix plays and its page is closed.
    func testThePlayingMixGetsItsTracklistWhenTheSearchEnds() async {
        let found = mix!
        mix.state = .searching; mix.tunes = []
        server.setTracklists([mix])
        await tracklists.loadList()
        playMix()
        await eventually("loaded") { self.tracklists.mixes[self.id] != nil }
        XCTAssertNil(player.playingMix)
        let follow = Task { await tracklists.followPlaying(id, every: .milliseconds(20)) }
        let calls = asked
        await eventually("asks while Coral looks") { self.asked > calls + 2 }
        XCTAssertNil(player.playingMix)
        server.setTracklists([found])
        await eventually("the tunes") { self.player.showing?.heading == "One" }
        XCTAssertEqual(player.publishedNowPlaying?.title, "One")
        await follow.value
        let after = asked
        try? await Task.sleep(for: .milliseconds(100))
        XCTAssertEqual(asked, after, "asks no more")
        player.next()
        XCTAssertEqual(player.showing?.heading, "Two")
    }

    func testTheLockScreenShowsTheTune() async {
        await tracklists.load(id)
        playMix()
        XCTAssertEqual(player.publishedNowPlaying?.title, "One")
        XCTAssertEqual(player.publishedNowPlaying?.artist, "Anile")
        XCTAssertEqual(player.publishedNowPlaying?.album, "Summer Mix")
        player.lockScreen(.next)
        XCTAssertEqual(player.publishedNowPlaying?.title, "Two")
        XCTAssertEqual(player.publishedNowPlaying?.elapsed, 100)
        XCTAssertEqual(player.publishedNowPlaying?.duration, 3_600)
        player.lockScreen(.seek(to: 310))
        XCTAssertEqual(player.publishedNowPlaying?.title, "Summer Mix", "ID - ID: the mix")
        XCTAssertEqual(player.publishedNowPlaying?.album, "Album")
        // The next tune begins by itself.
        player.seek(to: 199)
        player.handleForTesting(.timePos(199.1))
        XCTAssertEqual(player.publishedNowPlaying?.title, "Two")
        player.handleForTesting(.timePos(200))
        XCTAssertEqual(player.publishedNowPlaying?.title, "Three")
    }

    func testAnotherDevicePlaysTheMix() async {
        await tracklists.load(id)
        var sent: [HubCommand] = []
        player.remote = { sent.append($0) }
        let item = QueueItem(track: Track(mix.track), artwork: nil)
        player.mirror(.init(items: [item], index: 0, playing: true, position: 110, shuffle: false, unshuffled: [], repeatMode: .off,
                            autoplay: false, context: nil, source: "Test", device: "Studio Mac"))
        XCTAssertEqual(player.showing?.heading, "Two")
        XCTAssertEqual(player.nowPlaying?.title, "Two")
        player.tick(position: 201)
        XCTAssertEqual(player.showing?.heading, "Three")
        XCTAssertEqual(player.publishedNowPlaying?.artist, "Break · Studio Mac")
        player.lockScreen(.next)
        player.lockScreen(.previous)
        XCTAssertEqual(sent.map(\.kind), [.Seek, .Seek])
        XCTAssertEqual(sent.map(\.positionMs), [300_000, 200_000])
        // A tap on a tune of a mix that doesn't play there yet.
        player.play(tracks: [Track(mix.track)], position: 100, from: "Test")
        XCTAssertEqual(sent.suffix(2).map(\.kind), [.PlayTracks, .Seek])
        XCTAssertEqual(sent.last?.positionMs, 100_000)
    }
}
