import XCTest

/// Task 387: what the app saves on the phone (play history, album details, the album and artist lists, playlists)
/// comes back after a relaunch, online and offline. The screenshots are the before and after of the move to SQLite.
/// The playlist is CORAL_TEST_PLAYLIST (default "Late night"), made on the server before the run.
final class StoredLibraryUITests: CoralUITestCase {
    func testTheSavedLibraryComesBackAfterARelaunch() throws {
        let albumName = try albumToPlay()
        let artist = try albumArtist()
        let playlist = env["CORAL_TEST_PLAYLIST"] ?? "Late night"
        let tag = env["CORAL_TEST_TAG"] ?? "saved"
        waitForHub()

        // Play the album (the history), open its page (its details) and the playlist (its tracks).
        openAlbum(albumName)
        tapWhenReady(pagePlay, "Play on \(albumName)")
        XCTAssertTrue(app.buttons["Open now playing"].firstMatch.appears(within: 20), "the album didn't start")
        openPlaylist(playlist)

        // A relaunch: everything comes from what's saved, then the server.
        try debugLaunch(offline: false)
        waitForHub()
        settledShot("\(tag)-home")
        openLibrary("Albums")
        let sort = app.buttons["sort-albums"].firstMatch
        XCTAssertTrue(sort.appears(within: 10), "Albums didn't open")
        settledShot("\(tag)-albums")
        pickAlbumSort(AlbumSortLabel.played)
        settledShot("\(tag)-albums-played")
        pickAlbumSort(AlbumSortLabel.added)
        openLibrary("Artists")
        XCTAssertTrue(app.buttons["sort-artists"].firstMatch.appears(within: 10), "Artists didn't open")
        settledShot("\(tag)-artists")
        openAlbum(albumName)
        settledShot("\(tag)-album")
        tapWhenReady(app.buttons[artist].firstMatch, "the artist on \(albumName)")
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.appears(within: 10), "the artist page didn't open")
        let mostPlayed = app.staticTexts["Your most played"].firstMatch
        XCTAssertTrue(scrollTo(mostPlayed, up: true), "no Your most played on \(artist)'s page")
        settledShot("\(tag)-artist-mostplayed")
        tapButton("Playlists")
        let listed = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", playlist + ", ")).firstMatch
        XCTAssertTrue(listed.appears(within: 15), "\(playlist) isn't listed")
        settledShot("\(tag)-playlists")
        openPlaylist(playlist)
        settledShot("\(tag)-playlist")

        // Offline: the saved lists.
        try debugLaunch(offline: true)
        // Nothing is downloaded, so offline Home has no Recently added.
        XCTAssertTrue(app.buttons["Search"].firstMatch.appears(within: 30), "the tabs didn't show offline")
        settledShot("\(tag)-offline-home")
        // Offline, Search and Playlists list only what's downloaded (Downloaded only is on): nothing here.
        tapButton("Playlists")
        settledShot("\(tag)-offline-playlists")
        let field = openSearch()
        field.enter(albumName, in: app)
        settledShot("\(tag)-offline-search")
    }

    /// The Albums tab's labels for its sorts (AlbumSort).
    private enum AlbumSortLabel {
        static let added = "Recently added", played = "Recently played"
    }

    private func pickAlbumSort(_ label: String) {
        // The menu's item (each has a checkmark): the Library overview's Recently played row has the same label and stays
        // loaded off screen.
        let item = app.buttons.containing(.image, identifier: "checkmark").matching(NSPredicate(format: "label == %@", label)).firstMatch
        tap(app.buttons["sort-albums"].firstMatch, opens: item, "the Albums sort menu")
        tapWhenReady(item, "\(label) in the sort menu")
        XCTAssertTrue(item.disappears(within: 5), "the sort menu stayed open")
    }

    /// Opens the playlist from the Playlists tab and waits for its tracks.
    private func openPlaylist(_ name: String) {
        tapButton("Playlists")
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name + ", ")).firstMatch
        if !row.exists { tapButton("Playlists") }
        XCTAssertTrue(row.appears(within: 15), "\(name) isn't listed")
        let entry = trackMenus.firstMatch
        tap(row, opens: entry, "\(name)'s row")
        settle()
    }
}
