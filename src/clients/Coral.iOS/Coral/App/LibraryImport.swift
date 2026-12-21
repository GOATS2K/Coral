import Foundation

/// The one-time import of what older builds kept in JSON files (`Offline/details.json`, `playlists.json`,
/// `albums.json`, `artists.json`) and in the `history` default.
///
/// Each source is decoded with `SavedJSON`, written in one transaction, then deleted. Rows already in the database
/// are newer and win. A source that can't be read is kept and logged, and the next launch tries again; so does one
/// whose write or delete failed.
extension LibraryOwner {
    var detailsFile: URL { offline.appending(path: "details.json") }
    var playlistsFile: URL { offline.appending(path: "playlists.json") }
    var albumsFile: URL { offline.appending(path: "albums.json") }
    var artistsFile: URL { offline.appending(path: "artists.json") }

    func importAll(_ db: Database) {
        let now = Date().timeIntervalSince1970
        importFile(detailsFile, "details.json", [String: AlbumDetail].self, db) { details in
            let s = try db.prepare("INSERT OR IGNORE INTO album_detail (album_id, detail, opened) VALUES (?, ?, ?)")
            // Imported details count as opened now, so none is pruned in the first 90 days after the upgrade.
            for (id, d) in details { try s.run([.text(id), .blob(try encoder.encode(d)), .double(now)]) }
            return details.count
        }
        importFile(playlistsFile, "playlists.json", Playlists.Saved.self, db) { saved in
            // A list already in the database is newer: only playlists it doesn't have yet are added.
            if try value("playlists_saved", db) == nil {
                let s = try db.prepare("INSERT OR IGNORE INTO playlist_summary (playlist_id, position, summary) VALUES (?, ?, ?)")
                for (i, p) in saved.list.enumerated() { try s.run([.text(p.id), .int(Int64(i)), .blob(try encoder.encode(p))]) }
                try setValue("playlists_saved", Data([1]), db)
                try setValue("favourites", try saved.favourites.map { try encoder.encode($0) }, db)
            }
            let have = Set(try db.query("SELECT playlist_id FROM playlist") { $0.text(0) ?? "" })
            for (id, p) in saved.details ?? [:] where !have.contains(id) { try write(Playlists.ordered(p), db) }
            return saved.list.count
        }
        importFile(albumsFile, "albums.json", [Album].self, db) { albums in
            guard try db.query("SELECT COUNT(*) FROM library_album", row: { $0.int(0) ?? 0 }).first == 0 else { return 0 }
            let s = try db.prepare("INSERT OR IGNORE INTO library_album (album_id, position, album) VALUES (?, ?, ?)")
            for (i, a) in albums.enumerated() { try s.run([.text(a.id), .int(Int64(i)), .blob(try encoder.encode(a))]) }
            return albums.count
        }
        importFile(artistsFile, "artists.json", [ArtistListItem].self, db) { artists in
            guard try value("artists_saved", db) == nil else { return 0 }
            let s = try db.prepare("INSERT OR IGNORE INTO library_artist (artist_id, position, artist) VALUES (?, ?, ?)")
            for (i, a) in artists.enumerated() { try s.run([.text(a.id), .int(Int64(i)), .blob(try encoder.encode(a))]) }
            try setValue("artists_saved", Data([1]), db)
            return artists.count
        }
        importHistory(db)
        // The folder goes once it is empty.
        if (try? FileManager.default.contentsOfDirectory(atPath: offline.path))?.isEmpty == true {
            try? FileManager.default.removeItem(at: offline)
        }
    }

    private func importFile<T: Decodable>(_ file: URL, _ name: String, _ type: T.Type, _ db: Database, write: (T) throws -> Int) {
        guard let data = try? Data(contentsOf: file) else { return }
        guard let value = SavedJSON.decode(type, from: data) else {
            log.error("\(name, privacy: .public) not read. File kept.")
            return
        }
        do {
            let n = try db.transaction { try write(value) }
            try FileManager.default.removeItem(at: file)
            log.info("imported \(n) rows from \(name, privacy: .public)")
        } catch {
            log.error("import of \(name, privacy: .public) failed: \(String(describing: error), privacy: .public)")
        }
    }

    /// The `history` default: its counts, album times, last album and songs. Rows already here are newer and stay.
    private func importHistory(_ db: Database) {
        guard let defaults = defaultsSuite.map({ UserDefaults(suiteName: $0) }) ?? UserDefaults.standard,
              let data = defaults.data(forKey: History.key) else { return }
        guard let h = try? JSONDecoder().decode(History.self, from: SavedJSON.upgrade(data)) else {
            log.error("history not read. Kept.")
            return
        }
        do {
            try db.transaction {
                let track = try db.prepare("INSERT OR IGNORE INTO played_track (track_id, plays, track) VALUES (?, ?, ?)")
                for id in Set(h.songs.keys).union(h.songInfo.keys) {
                    try track.run([.text(id), .int(Int64(h.songs[id] ?? 0)), .blobOrNull(try h.songInfo[id].map { try encoder.encode($0) })])
                }
                let album = try db.prepare("INSERT OR IGNORE INTO played_album (album_id, plays, last_played) VALUES (?, ?, ?)")
                for id in Set(h.albums.keys).union(h.albumPlayed.keys) {
                    try album.run([.text(id), .int(Int64(h.albums[id] ?? 0)), h.albumPlayed[id].map { .double($0) } ?? .null])
                }
                let artist = try db.prepare("INSERT OR IGNORE INTO played_artist (artist_id, plays) VALUES (?, ?)")
                for (id, n) in h.artists { try artist.run([.text(id), .int(Int64(n))]) }
                if let last = h.lastAlbum, try value("last_album", db) == nil { try setValue("last_album", Data(last.utf8), db) }
            }
            defaults.removeObject(forKey: History.key)
            log.info("imported the history, \(h.songs.count) songs")
        } catch {
            log.error("import of the history failed: \(String(describing: error), privacy: .public)")
        }
    }
}
