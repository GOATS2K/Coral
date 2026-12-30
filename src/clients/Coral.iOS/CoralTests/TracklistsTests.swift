import XCTest
@testable import Coral

/// The tracklists against a server that has one mix, and what the player and the lock screen show of it.
@MainActor
final class TracklistsTests: TracksTestCase {
    private let id = "mix1"
    private var mix: Mix!
    private var tracklists: Tracklists { app.tracklists }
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

    // MARK: Making one

    private func undo() throws { tracklists.run(try XCTUnwrap(app.nav.queueNotice?.tracklist)) }

    func testMakingOneOpensItsPage() async {
        mix.state = .searching; mix.tunes = []
        server.setTracklists([])
        server.setSuggested([id], making: [mix])
        await tracklists.loadList()
        XCTAssertEqual(tracklists.suggested, [id])
        app.nav.nowPlayingOpen = true
        tracklists.make([id])
        await eventually("its page") { self.app.nav.path.last == .mix(self.id) }
        XCTAssertFalse(app.nav.nowPlayingOpen)
        XCTAssertTrue(tracklists.suggested.isEmpty)
        XCTAssertEqual(tracklists.mixes[id]?.working, true)
        XCTAssertNil(app.nav.queueNotice)
    }

    /// The answer comes after the user has opened another page.
    func testMakingOneOpensNothingElsewhere() async {
        server.setTracklists([])
        server.setSuggested([id], making: [mix])
        server.hold("MakeTracklists")
        tracklists.make([id])
        app.nav.path = [.albums]
        server.release("MakeTracklists")
        // Its last call.
        await eventually("made") { self.server.calls.contains { $0.operation == "MixTracks" } }
        XCTAssertTrue(tracklists.has(id))
        XCTAssertEqual(app.nav.path, [.albums])
    }

    func testMakingTwoStaysOnThePage() async {
        var other = mix!
        other.track.id = "mix2"
        server.setTracklists([])
        server.setSuggested([id, "mix2"], making: [mix, other])
        await tracklists.loadList()
        tracklists.make([id, "mix2"])
        await eventually("the notice") { self.app.nav.queueNotice?.text == "Finding the tracks in 2 mixes" }
        XCTAssertTrue(app.nav.path.isEmpty)
        XCTAssertTrue(tracklists.has("mix2"))
    }

    func testAHiddenOfferComesBackWithUndo() async throws {
        server.setTracklists([])
        server.setSuggested([id])
        await tracklists.loadList()
        tracklists.hideOffer([id])
        await eventually("hidden") { self.app.nav.queueNotice?.text == "Hidden" }
        XCTAssertTrue(tracklists.suggested.isEmpty)
        try undo()
        await eventually("offered again") { self.tracklists.suggested == [self.id] }
    }

    func testARemovedTracklistComesBackWithUndo() async throws {
        await tracklists.loadList()
        await tracklists.load(id)
        app.nav.path = [.mixes, .mix(id)]
        tracklists.removeTracklist(mix)
        await eventually("removed") { self.app.nav.queueNotice?.text == "Tracklist removed" }
        XCTAssertEqual(app.nav.path, [.mixes])
        XCTAssertFalse(tracklists.has(id))
        try undo()
        await eventually("back") { self.tracklists.has(self.id) }
        XCTAssertEqual(app.nav.path, [.mixes], "Undo opens no page")
    }

    /// The list was asked for before the tracklist went, and is answered after it.
    func testAnOldListDoesNotBringARemovedOneBack() async {
        await tracklists.loadList()
        server.hold("Mixes")
        let old = Task { await tracklists.loadList() }
        await eventually("asked") { self.server.calls.count { $0.operation == "Mixes" } == 2 }
        tracklists.removeTracklist(mix)
        await eventually("removed") { self.server.calls.count { $0.operation == "Mixes" } == 3 }
        server.release("Mixes")
        await old.value
        XCTAssertFalse(tracklists.has(id))
    }

    /// Tracks over 15 minutes, on a server that has Mixes.
    func testWhichTracksCanGetOne() async {
        let long = Track(MixDesign.track("long", "Long", seconds: 16 * 60)), short = Track(MixDesign.track("short", "Short"))
        XCTAssertFalse(tracklists.canMake(long), "an older server")
        app.mixes.design([])
        XCTAssertTrue(tracklists.canMake(long))
        XCTAssertFalse(tracklists.canMake(short))
        await tracklists.loadList()
        XCTAssertFalse(tracklists.canMake(Track(mix.track)), "it has one")
    }

    // MARK: A search that ends

    private func endSearch(on page: [Route]) async {
        var searched = mix!
        searched.state = .searching; searched.tunes = []
        server.setTracklists([searched])
        await tracklists.loadList()
        XCTAssertEqual(tracklists.listed[id]?.state, .searching)
        app.nav.path = page
        server.setTracklists([mix])
        await tracklists.loadList()
    }

    func testTheEndOfASearchIsANotice() async throws {
        await endSearch(on: [])
        XCTAssertEqual(app.nav.queueNotice?.text, "Scan complete.")
        XCTAssertEqual(tracklists.found[id]?.text, "1 of 4 tracks found, 2 maybe.")
        XCTAssertEqual(app.nav.queueNotice?.tracklist?.title, "Go to tracklist")
        try undo()
        XCTAssertEqual(app.nav.path, [.mix(id)])
        XCTAssertTrue(tracklists.found.isEmpty, "seen")
    }

    /// The album's card says it, the mix's own page shows it.
    func testTheEndOfASearchOnItsPages() async {
        await endSearch(on: [.album(mix.track.album.id)])
        XCTAssertNil(app.nav.queueNotice)
        XCTAssertNotNil(tracklists.found[id])
        tracklists.seen([id])
        await endSearch(on: [.mix(id)])
        XCTAssertNil(app.nav.queueNotice)
        XCTAssertTrue(tracklists.found.isEmpty)
    }

    // MARK: The library hub

    /// The library hub without a connection.
    private final class Hub: HubClient {
        override func start() {}
        override func stop() {}
        func send(_ message: String, _ args: String) { receiveForTesting(#"{"type":1,"target":"\#(message)","arguments":[\#(args)]}"#) }
    }

    private func listen() async -> Hub {
        let hub = Hub { nil }
        let listening = Task { await tracklists.listen(to: hub) }
        addTeardownBlock { listening.cancel() }
        await eventually("listens") { hub.onConnected != nil }
        return hub
    }

    /// The search ends while the mix plays and its page is closed.
    func testTheHubTellsOfASearch() async {
        let found = mix!
        mix.state = .searching; mix.tunes = []
        server.setTracklists([mix])
        await tracklists.loadList()
        playMix()
        await eventually("loaded") { self.tracklists.mixes[self.id] != nil }
        XCTAssertNil(player.playingMix)
        let hub = await listen()
        hub.send("MixMoved", #""mix1",{"percent":80,"found":20}"#)
        XCTAssertEqual(tracklists.listed[id]?.progress, .init(percent: 80, found: 20))
        server.setTracklists([found])
        hub.send("MixChanged", #""mix1""#)
        await eventually("the tunes") { self.player.showing?.heading == "One" }
        XCTAssertEqual(player.publishedNowPlaying?.title, "One")
        await eventually("the notice") { self.app.nav.queueNotice?.text == "Scan complete." }
        player.next()
        XCTAssertEqual(player.showing?.heading, "Two")
    }

    /// The search ended while the hub was away.
    func testAConnectionCatchesUp() async {
        let found = mix!
        mix.state = .searching; mix.tunes = []
        server.setTracklists([mix])
        await tracklists.load(id)
        await tracklists.loadList()
        let hub = await listen()
        server.setTracklists([found])
        hub.onConnected?()
        await eventually("the tunes") { self.tunes.count == 4 }
        await eventually("the notice") { self.app.nav.queueNotice?.text == "Scan complete." }
    }

    // MARK: Choose track

    func testChoosingATrackAndUndo() async throws {
        let one = MixDesign.track("one", "Match One"), two = MixDesign.track("other", "Match Two")
        mix.tunes[1] = MixDesign.tune(100, track: one, maybe: true, matches: [one, two])
        server.setTracklists([mix])
        await tracklists.load(id)
        tracklists.choose(two, for: tunes[1].id, in: id)
        XCTAssertEqual(tunes[1].name, "Match Two", "at once")
        XCTAssertFalse(tunes[1].maybe)
        await eventually("saved") { self.app.nav.queueNotice?.text == "Saved" }
        XCTAssertEqual(server.tracklists[0].tunes[1].track?.id, "other")
        XCTAssertTrue(server.tracklists[0].edited)
        try undo()
        await eventually("back") { self.server.tracklists[0].revision == 3 && self.tunes[1].name == "Match One" }
        XCTAssertTrue(tunes[1].maybe)
        XCTAssertFalse(server.tracklists[0].edited)
    }

    func testUndoAfterAnotherChange() async throws {
        await tracklists.load(id)
        tracklists.choose(try XCTUnwrap(tunes[1].matches.first), for: tunes[1].id, in: id)
        await eventually("saved") { self.app.nav.queueNotice?.text == "Saved" }
        let action = try XCTUnwrap(app.nav.queueNotice?.tracklist)
        tracklists.confirm(tunes[2].id, in: id)
        await eventually("the other change") { self.server.tracklists[0].revision == 3 }
        tracklists.run(action)
        await eventually("the notice") { self.app.nav.queueNotice?.text == "Couldn’t undo. The tracklist changed." }
        XCTAssertFalse(server.tracklists[0].tunes[2].maybe)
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
