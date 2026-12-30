#if DEBUG
import SwiftUI

/// Task 385's views with fake data (names from the coral service's test library): Tracks by title, by artist, with a
/// search and with no match; Albums by title and by Recently played; Home's Favourites; a playlist page. The real
/// views on models with design data, each with its own settings store, so a preview or shot leaves the app's alone.
enum LibraryListsDesign {
    enum Case: String, CaseIterable {
        case tracksTitle = "tracks-title", tracksArtist = "tracks-artist", tracksModified = "tracks-modified", tracksFind = "tracks-find", tracksNone = "tracks-find-none",
             albumsTitle = "albums-title", albumsPlayed = "albums-played", homeFavourites = "home-favourites", playlist = "playlist-page"
    }

    static let songs: [(String, String, String)] = [
        ("Archangel", "Burial", "Untrue"), ("Untrue", "Burial", "Untrue"), ("Near Dark", "Burial", "Untrue"),
        ("Homeless", "Burial", "Untrue"), ("In McDonalds", "Burial", "Untrue"), ("Endorphin", "Burial", "Untrue"),
        ("2 Of Amerikaz Most Wanted", "2Pac", "All Eyez On Me"), ("All About U", "2Pac", "All Eyez On Me"),
        ("Ambitionz Az A Ridah", "2Pac", "All Eyez On Me"), ("Can't C Me", "2Pac", "All Eyez On Me"),
        ("Crazy", "Calibre", "Musique Concrete"), ("Version", "Calibre", "Musique Concrete"), ("Always", "Calibre", "Musique Concrete"),
        ("Aquemini", "OutKast", "Aquemini"), ("Chonkyfire", "OutKast", "Aquemini"), ("Mamacita", "OutKast", "Aquemini"),
        ("キスカ", "山下達郎", "Pacific"), ("最後の楽園", "細野晴臣", "Pacific"), ("パッション・フラワー", "鈴木茂", "Pacific"),
    ]

    static var tracks: [Track] {
        songs.enumerated().map { i, s in
            Track(id: "design-track-\(i)", title: s.0, durationInSeconds: 240, trackNumber: Int32(i + 1), discNumber: 1,
                  sortIndex: Int32(i), album: .init(id: "design-album-\(s.2)", name: s.2),
                  artists: [.init(id: "design-artist-\(s.1)", name: s.1, favorited: false, role: .main)], genres: [], favorited: false,
                  format: .init(sampleRate: 44100, bitrate: 1000))
        }
    }

    /// Newest added first.
    static let albumRows: [(String, String, Int32)] = [
        ("Untrue", "Burial", 2007), ("Pacific", "山下達郎", 1978), ("Musique Concrete", "Calibre", 2001),
        ("All Eyez On Me", "2Pac", 2001), ("Aquemini", "OutKast", 1998), ("Travel Light", "Children of Zeus", 2018),
        ("Liquid Swords", "GZA", 1995), ("Kodak Dreams", "Submorphics", 2020),
    ]

    static var albums: [Album] {
        albumRows.enumerated().map { i, a in
            Album(id: "design-album-\(a.0)", name: a.0, artists: [.init(id: "design-artist-\(a.1)", name: a.1, favorited: false)],
                  releaseYear: a.2, createdAt: Date(timeIntervalSince1970: 1_797_000_000 - Double(i) * 86_400),
                  modifiedAt: Date(timeIntervalSince1970: 1_797_000_000 - Double((i * 5) % 8) * 86_400), favorited: false)
        }
    }

    /// Plays on this phone: Aquemini last, then Untrue; Burial most played, then OutKast; 2Pac and Calibre tie.
    static var history: History {
        var h = History()
        h.artists = ["design-artist-Burial": 9, "design-artist-OutKast": 4, "design-artist-2Pac": 2, "design-artist-Calibre": 2,
                     "design-artist-山下達郎": 1]
        h.albumPlayed = ["design-album-Aquemini": 300, "design-album-Untrue": 200, "design-album-Pacific": 100]
        h.albums = ["design-album-Aquemini": 4, "design-album-Untrue": 9, "design-album-Pacific": 1]
        h.lastAlbum = nil
        return h
    }

    static let playlistId = "design-playlist"

    /// Entries stored out of order: the page shows them by position.
    static var playlist: Playlist {
        let t = tracks
        let positions: [Int32] = [3, 0, 5, 1, 4, 2]
        let entries = positions.enumerated().map { i, p in
            PlaylistTrack(id: "design-entry-\(i)", position: p, addedAt: Date(timeIntervalSince1970: 0), track: t[i * 3])
        }
        return Playlist(id: playlistId, name: "Late night", description: "", trackCount: Int32(entries.count), durationInSeconds: 1440,
                        artworks: [], createdAt: Date(timeIntervalSince1970: 0), updatedAt: Date(timeIntervalSince1970: 0), tracks: entries)
    }

    @MainActor static func app(_ c: Case) -> AppModel {
        let app = AppModel()
        app.listening.design(history)
        app.catalog.design(albums: albums)
        app.library.design(tracks: tracks)
        app.modifiedOrder.design(places: Dictionary(uniqueKeysWithValues: tracks.enumerated().map { ($1.id, ($0 * 7) % tracks.count) }))
        app.playlists.design(playlist)
        return app
    }

    static func store(_ c: Case) -> UserDefaults {
        let s = UserDefaults(suiteName: "app.coral.ios.design.\(c.rawValue)")!
        s.set(c == .tracksArtist ? "artist" : c == .tracksModified ? TrackQuery.modified : "title", forKey: "tracksSort")
        s.set(c == .albumsPlayed ? AlbumSort.played.rawValue : AlbumSort.title.rawValue, forKey: "albumsSort")
        s.set("list", forKey: "libraryLayout")
        s.set(false, forKey: "albumsDownloadedOnly")
        return s
    }

    struct Board: View {
        let c: Case
        @State private var app: AppModel
        @State private var player = Player()
        @State private var accent = Accent()

        init(c: Case) {
            self.c = c
            _app = State(initialValue: LibraryListsDesign.app(c))
        }

        var body: some View {
            Group {
                switch c {
                case .tracksTitle, .tracksArtist, .tracksModified: NavigationStack { TracksView() }
                case .tracksFind: NavigationStack { TracksView(query: "burial") }
                case .tracksNone: NavigationStack { TracksView(query: "zzqx") }
                case .albumsTitle, .albumsPlayed: NavigationStack { AlbumsLibraryPage() }.environment(\.tabSection, .library)
                case .homeFavourites: HubView(section: .home).environment(\.tabSection, .home)
                case .playlist: NavigationStack { UserPlaylistView(id: LibraryListsDesign.playlistId) }
                }
            }
            .environment(app)
            .environment(player)
            .environment(accent)
            .defaultAppStorage(LibraryListsDesign.store(c))
            .background(Theme.ground)
        }
    }
}

#Preview("Tracks by title") { LibraryListsDesign.Board(c: .tracksTitle) }
#Preview("Tracks by artist") { LibraryListsDesign.Board(c: .tracksArtist) }
#Preview("Tracks by recently modified") { LibraryListsDesign.Board(c: .tracksModified) }
#Preview("Tracks, search") { LibraryListsDesign.Board(c: .tracksFind) }
#Preview("Tracks, no match") { LibraryListsDesign.Board(c: .tracksNone) }
#Preview("Albums by title") { LibraryListsDesign.Board(c: .albumsTitle) }
#Preview("Albums, recently played") { LibraryListsDesign.Board(c: .albumsPlayed) }
#Preview("Home, favourites") { LibraryListsDesign.Board(c: .homeFavourites) }
#Preview("Playlist") { LibraryListsDesign.Board(c: .playlist) }
#Preview("Tracks by artist, light") { LibraryListsDesign.Board(c: .tracksArtist).preferredColorScheme(.light) }
#endif
