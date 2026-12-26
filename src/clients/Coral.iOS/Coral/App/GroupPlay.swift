import Foundation

/// Play and Shuffle for a label, a genre, a year and the compilations: one request, or the downloaded tracks offline.
@MainActor
final class GroupPlay {
    weak var app: AppModel?
    /// Each start's number: an answer plays only while it is the latest.
    private var number = 0
    /// The start that is running (tests wait for it).
    private(set) var running: Task<Void, Never>?

    /// Plays `group` as its page shows it, newest or oldest release first, or in random order.
    func start(_ group: AlbumGroup, oldestFirst: Bool = false, shuffled: Bool, player: Player) {
        guard let app else { return }
        number += 1
        let n = number, api = app.api, starts = player.starts
        // Signed out, or the user started something else: the answer changes nothing.
        let current = { [weak self, weak app, weak player] in self?.number == n && app?.api === api && player?.starts == starts }
        running = Task {
            var key = group.key
            var tracks: [Track]?
            if !app.reachability.offline, let api {
                do {
                    do { tracks = try await Self.fetch(key, oldestFirst, shuffled, api) } catch APIError.notFound {
                        // The label or genre has a new id, or is gone.
                        await app.loadLibrary()
                        await app.catalog.facets.building?.value
                        guard let new = app.catalog.facets.lists.group(key, name: group.name) else { throw APIError.notFound(group.name) }
                        key = new.key
                        tracks = try await Self.fetch(key, oldestFirst, shuffled, api)
                    }
                } catch {
                    guard current() else { return }
                    Log.player.error("group start failed: \(error.localizedDescription, privacy: .public)")
                    guard app.reachability.offline else {
                        app.nav.queueNotice = QueueNotice(text: TrackShuffle.failure(shuffled ? .shuffle : .play), cover: false)
                        return
                    }
                }
            }
            if tracks == nil {
                let local = app.downloads.localTracks, hidden = app.recommendations.hidden
                tracks = await Task.detached(priority: .userInitiated) {
                    Self.downloaded(group, local, oldestFirst: oldestFirst, shuffled: shuffled, hidden: hidden)
                }.value
            }
            guard current(), let tracks, !tracks.isEmpty || app.reachability.offline else { return }
            // Shuffle's tracks are in random order already.
            if !tracks.isEmpty { player.shuffle = false }
            player.play(tracks: tracks, from: group.name, context: .group(key))
        }
    }

    private static func fetch(_ key: GroupKey, _ oldestFirst: Bool, _ shuffled: Bool, _ api: CoralAPI) async throws -> [Track] {
        var query = Operations.GroupTracks.Input.Query(order: oldestFirst ? .oldest : .newest, shuffle: shuffled, limit: Int32(TrackShuffle.most))
        switch key {
        case .label(let id): query.labelId = id
        case .genre(let id): query.genreId = id
        case .year(let year): query.year = Int32(year)
        case .compilations: query.compilations = true
        }
        return try await api.run { [query] in try await $0.groupTracks(query: query).ok.body.json }
    }

    /// The group's downloaded tracks, with the server's rules (`TrackGroupService`).
    nonisolated static func downloaded(_ group: AlbumGroup, _ local: [Track], oldestFirst: Bool, shuffled: Bool, hidden: Set<String>) -> [Track] {
        let albums = oldestFirst ? group.oldest.flatMap(\.albums) : group.albums
        let place = Dictionary(uniqueKeysWithValues: albums.enumerated().map { ($0.element.id, $0.offset) })
        var tracks = local.filter { place[$0.album.id] != nil }
        if case .genre = group.key {
            let key = genreKey(group.name)
            tracks = tracks.filter { $0.genres.contains { genreKey($0.name) == key } }
        }
        if shuffled {
            let short = tracks.filter { $0.durationInSeconds <= TrackShuffle.longest && !hidden.contains($0.id) }
            tracks = (short.isEmpty ? tracks : short).shuffled()
        } else {
            tracks.sort { (place[$0.album.id]!, $0.sortIndex, $0.id) < (place[$1.album.id]!, $1.sortIndex, $1.id) }
        }
        return Array(tracks.prefix(TrackShuffle.most))
    }

    /// The server's `MergedNames.GenreKey`: letters, digits and combining marks in lower case, so "Hip-Hop" is "Hip Hop".
    nonisolated static func genreKey(_ name: String) -> String {
        let lower = name.trimmingCharacters(in: .whitespacesAndNewlines).lowercased()
        let key = String(String.UnicodeScalarView(lower.unicodeScalars.filter {
            switch $0.properties.generalCategory {
            case .uppercaseLetter, .lowercaseLetter, .titlecaseLetter, .modifierLetter, .otherLetter, .decimalNumber,
                 .nonspacingMark, .spacingMark, .enclosingMark: true
            default: false
            }
        }))
        return key.isEmpty ? lower : key
    }
}
