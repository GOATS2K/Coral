import Foundation

/// One line of a mix's tracklist (the server's `MixTuneDto`). No title: "ID - ID".
struct MixTune: Decodable, Equatable, Identifiable {
    /// The library's track, when the tune is in the library.
    struct LibraryTrack: Decodable, Equatable {
        struct AlbumRef: Decodable, Equatable { let id: String }
        let title: String
        let artists: [TrackArtist]
        let album: AlbumRef
    }

    var id = UUID()
    /// In seconds from the start of the mix.
    let start: Int
    var track: LibraryTrack?
    var artist: String?
    var title: String?
    /// Coral isn't sure.
    var maybe = false
    /// Played over the tune before it ("w/"): no step of its own.
    var over = false

    /// Nobody knows it.
    var unknown: Bool { track == nil && title == nil }
    var name: String { track?.title ?? title ?? "ID - ID" }
    var artistLine: String { track.map { ArtistRef.line($0.artists) } ?? artist ?? "" }
}

/// A mix's tracklist, and where Next and Previous go in it.
struct MixTracklist: Decodable, Equatable {
    let trackId: String
    /// The steps only, in order: no "w/" lines.
    let steps: [MixTune]

    init(trackId: String, tunes: [MixTune]) {
        self.trackId = trackId
        steps = tunes.filter { !$0.over }.sorted { $0.start < $1.start }
    }

    /// The server's `MixDto`.
    private enum CodingKeys: CodingKey { case track, tunes }
    private struct Mix: Decodable { let id: String }
    init(from decoder: any Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        self.init(trackId: try c.decode(Mix.self, forKey: .track).id, tunes: try c.decode([MixTune].self, forKey: .tunes))
    }

    /// The step playing at a position. Half a second early counts: after a seek mpv can report a little before it.
    func step(at position: Double) -> Int? { steps.lastIndex { Double($0.start) <= position + 0.5 } }

    /// The step after the one playing. Nil after the last: then the queue moves on.
    func next(from position: Double) -> MixTune? {
        let i = (step(at: position) ?? -1) + 1
        return i < steps.count ? steps[i] : nil
    }

    /// `restart`: past 3 s in, the start of the tune playing (as for tracks), else the one before. Nil before the
    /// first: then the queue moves.
    func previous(from position: Double, restart: Bool) -> MixTune? {
        guard let i = step(at: position) else { return nil }
        if restart, position - Double(steps[i].start) >= 3 { return steps[i] }
        return i > 0 ? steps[i - 1] : nil
    }
}

/// The tracklist of the playing mix and the tune of the moment. `follow` runs on every position; `tune` changes only
/// when the next tune begins, so the views that show it redraw only then.
@MainActor @Observable
final class MixPlayback {
    var tracklists: [String: MixTracklist] = [:]
    private(set) var tracklist: MixTracklist?
    private(set) var tune: MixTune?

    func follow(_ trackId: String?, at position: Double) {
        let list = trackId.flatMap { tracklists[$0] }
        let now = list.flatMap { l in l.step(at: position).map { l.steps[$0] } }
        if list != tracklist { tracklist = list }
        if now != tune { tune = now }
    }

    #if DEBUG
    /// Design runs: CORAL_DEBUG_MIX is a file with one `MixDto`, until the app reads it from the server.
    func loadDesign() {
        guard let path = ProcessInfo.processInfo.environment["CORAL_DEBUG_MIX"] else { return }
        do {
            let list = try JSONDecoder().decode(MixTracklist.self, from: Data(contentsOf: URL(filePath: path)))
            tracklists[list.trackId] = list
        } catch {
            Log.player.error("design tracklist: \(error, privacy: .public)")
        }
    }
    #endif
}

/// What the player shows as playing: the track, or in a mix the tune of the moment.
struct NowShowing: Equatable {
    /// The queue item's id, or the tune's.
    let id: UUID
    let title: String
    /// The artist; in a mix "Artist · Mix title".
    let line: String
    let artwork: Artwork?
    /// What VoiceOver calls the cover.
    let coverName: String
    /// Coral isn't sure of the tune.
    var maybe = false
    /// "ID - ID": nobody knows the tune.
    var unknown = false
    /// The artists the line opens.
    var artists: [TrackArtist] = []

    @MainActor init(_ item: QueueItem) {
        id = item.id; title = item.track.title; line = item.track.artistLine
        artwork = item.artwork; coverName = item.track.album.name; artists = item.track.creditedArtists
    }

    /// A tune that isn't in the library has no cover of its own: the mix's.
    @MainActor init(_ tune: MixTune, in mix: QueueItem, catalog: Catalog?) {
        id = tune.id; title = tune.name
        line = [tune.artistLine, mix.track.title].filter { !$0.isEmpty }.joined(separator: " · ")
        artwork = tune.track.flatMap { catalog?.artwork($0.album.id) } ?? mix.artwork
        coverName = tune.track == nil ? mix.track.album.name : tune.name
        maybe = tune.maybe && !tune.unknown; unknown = tune.unknown
        artists = tune.track?.artists ?? []
    }
}

extension Player {
    var showing: NowShowing? {
        guard let current else { return nil }
        guard let tune = mix.tune, mix.tracklist?.trackId == current.track.id else { return NowShowing(current) }
        return NowShowing(tune, in: current, catalog: app?.catalog)
    }

    /// The covers on either side of the playing one: the tunes around it, or the tracks before and after the mix.
    var showingNeighbours: (previous: NowShowing?, next: NowShowing?) {
        let n = neighbours
        let outside = (previous: n.previous.map { NowShowing($0) }, next: n.next.map { NowShowing($0) })
        guard let current, let steps = mixSteps?.steps else { return outside }
        // From the tune, not the position: the player reads this, and would redraw on every position.
        let i = steps.firstIndex { $0.id == mix.tune?.id } ?? -1
        let show = { (i: Int) in steps.indices.contains(i) ? NowShowing(steps[i], in: current, catalog: self.app?.catalog) : nil }
        return (show(i - 1) ?? outside.previous, show(i + 1) ?? outside.next)
    }

    /// The tracklist Next and Previous step through. Not in a mix that can't play: there the queue moves on.
    var mixSteps: MixTracklist? {
        guard !canSkipError, let list = mix.tracklist, list.trackId == current?.track.id else { return nil }
        return list
    }
}
