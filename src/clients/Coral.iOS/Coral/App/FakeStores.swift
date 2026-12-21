#if DEBUG
import Foundation

/// Launch-time runs: `CORAL_DEBUG_FAKE_STORES=1` writes a large library in the files and the default older builds
/// kept (Offline/albums.json, artists.json, details.json, playlists.json and `history`), then quits. The next launch
/// reads them (main) or imports them (task 387; the app database is deleted first, so the import starts clean).
/// About the user's library: 2,400 albums, 3,000 artists, 1,000 opened album pages of 12 tracks, 10,000 played songs
/// and 30 playlists of 200 tracks.
enum FakeStores {
    static func writeIfAsked() {
        guard ProcessInfo.processInfo.environment["CORAL_DEBUG_FAKE_STORES"] != nil else { return }
        let dir = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appending(path: "Offline", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        let day = 86_400.0, start = 1_700_000_000.0
        let artists = (0..<3_000).map { ArtistListItem(id: "fake-artist-\($0)", name: "Artist \($0)", favorited: false, releaseCount: 1) }
        let albums = (0..<2_400).map { n in
            Album(id: "fake-album-\(n)", name: "Album \(n)", artists: [.init(id: "fake-artist-\(n % 3_000)", name: "Artist \(n % 3_000)", favorited: false)],
                  releaseYear: Int32(1970 + n % 55), createdAt: Date(timeIntervalSince1970: start + Double(n) * day), favorited: false)
        }
        func track(_ n: Int) -> Track {
            let a = n / 12
            return Track(id: "fake-track-\(n)", title: "Track \(n)", durationInSeconds: 240, trackNumber: Int32(n % 12 + 1), discNumber: 1,
                         sortIndex: Int32(n % 12), album: .init(id: "fake-album-\(a)", name: "Album \(a)"),
                         artists: [.init(id: "fake-artist-\(a % 3_000)", name: "Artist \(a % 3_000)", favorited: false, role: .main)],
                         genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000))
        }
        var details: [String: AlbumDetail] = [:]
        for a in albums.prefix(1_000) {
            let n = Int(a.id.dropFirst("fake-album-".count))!
            details[a.id] = AlbumDetail(id: a.id, name: a.name, artists: a.artists, _type: a._type, releaseYear: a.releaseYear,
                                        artworks: nil, createdAt: a.createdAt, favorited: false,
                                        tracks: (0..<12).map { track(n * 12 + $0) }, genres: [])
        }
        var history = History()
        for n in 0..<10_000 {
            let t = track(n * 2)
            history.songs[t.id] = 1 + n % 9
            history.songInfo[t.id] = t
            history.albums[t.album.id, default: 0] += 1
            history.artists[t.artists[0].id, default: 0] += 1
            history.albumPlayed[t.album.id] = start + Double(n)
        }
        history.lastAlbum = "fake-album-0"
        let summaries = (0..<30).map { p in
            PlaylistSummary(id: "fake-playlist-\(p)", name: "Playlist \(p)", description: "", trackCount: 200, durationInSeconds: 48_000,
                            artworks: [], createdAt: Date(timeIntervalSince1970: start), updatedAt: Date(timeIntervalSince1970: start + Double(p)))
        }
        var playlists: [String: Playlist] = [:]
        for s in summaries {
            let p = Int(s.id.dropFirst("fake-playlist-".count))!
            let entries = (0..<200).map { i in
                PlaylistTrack(id: "fake-entry-\(p)-\(i)", position: Int32(i), addedAt: Date(timeIntervalSince1970: start), track: track(p * 200 + i))
            }
            playlists[s.id] = Playlist(id: s.id, name: s.name, description: "", trackCount: 200, durationInSeconds: 48_000, artworks: [],
                                       createdAt: s.createdAt, updatedAt: s.updatedAt, tracks: entries)
        }
        // A clean app database, so the next launch imports everything (task 387; older builds never read it).
        let support = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
        for name in ["Coral.sqlite", "Coral.sqlite-wal", "Coral.sqlite-shm"] { try? FileManager.default.removeItem(at: support.appending(path: name)) }
        let e = JSONEncoder()
        try? e.encode(albums).write(to: dir.appending(path: "albums.json"))
        try? e.encode(artists).write(to: dir.appending(path: "artists.json"))
        try? e.encode(details).write(to: dir.appending(path: "details.json"))
        try? e.encode(Playlists.Saved(list: summaries, favourites: nil, details: playlists)).write(to: dir.appending(path: "playlists.json"))
        UserDefaults.standard.set(try? e.encode(history), forKey: History.key)
        UserDefaults.standard.synchronize()
        exit(0)
    }
}
#endif
