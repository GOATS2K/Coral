import Foundation

/// One line of a mix's tracklist (the server's `MixTuneDto`). No title: "ID - ID".
struct MixTune: Decodable, Equatable, Identifiable {
    var id = UUID()
    /// In seconds from the start of the mix.
    let start: Int
    /// The library's track, when the tune is in the library.
    var track: Track?
    var artist: String?
    var title: String?
    /// Coral isn't sure.
    var maybe = false
    /// Played over the tune before it ("w/"): no step of its own.
    var over = false
    /// The tracks it can be. A Maybe with one can be confirmed in the player.
    var matches: [Track] = []

    /// Nobody knows it.
    var unknown: Bool { track == nil && title == nil }
    var name: String { track?.title ?? title ?? "ID - ID" }
    var artistLine: String { track.map { ArtistRef.line($0.artists) } ?? artist ?? "" }
}

/// A mix and what Coral does with it (the server's `MixDto`).
struct Mix: Decodable {
    enum State: String, Decodable { case learning = "Learning", waiting = "Waiting", searching = "Searching", ready = "Ready", failed = "Failed", searchFailed = "SearchFailed" }
    struct Learning: Decodable { let done: Int; let total: Int; let secondsLeft: Int? }
    struct Progress: Decodable { let percent: Int; let found: Int }
    let track: Track
    var state = State.ready
    var tunes: [MixTune] = []
    /// While Learning: how far Coral is with the library.
    var learning: Learning?
    /// While Searching (the server sends it in `GET /api/mixes`).
    var progress: Progress?
    /// Why the server can't search now.
    var problem: String?

    /// The tunes with a name that Coral is sure of. A Maybe is never counted as known.
    var known: Int { tunes.count { !$0.unknown && !$0.maybe } }
    var maybe: Int { tunes.count { !$0.unknown && $0.maybe } }
}

/// A mix's tracklist, and where Next and Previous go in it.
struct MixTracklist: Equatable {
    let trackId: String
    /// The steps only, in order: no "w/" lines.
    let steps: [MixTune]
    /// Every line in order, each "w/" line after the one it plays over.
    let lines: [MixTune]
    private var overs: [MixTune] { lines.filter(\.over) }

    init(trackId: String, tunes: [MixTune]) {
        self.trackId = trackId
        lines = tunes.sorted { ($0.start, $0.over ? 1 : 0) < ($1.start, $1.over ? 1 : 0) }
        steps = lines.filter { !$0.over }
    }

    /// The step playing at a position. Half a second early counts: after a seek mpv can report a little before it.
    func step(at position: Double) -> Int? { steps.lastIndex { Double($0.start) <= position + 0.5 } }

    /// The tunes heard at a position: the step, and from their start on, the ones played over it (a double).
    func tunes(at position: Double) -> [MixTune] {
        guard let i = step(at: position) else { return [] }
        return [steps[i]] + overs.filter { $0.start >= steps[i].start && Double($0.start) <= position + 0.5 }
    }

    /// A step with every tune played over it, also those still to come.
    func whole(_ step: MixTune) -> [MixTune] {
        guard let i = lines.firstIndex(where: { $0.id == step.id }) else { return [step] }
        return [step] + lines[(i + 1)...].prefix { $0.over }
    }

    /// The line where the step before this one starts, so a double stays together. 0 for the first.
    func stepStart(before line: Int) -> Int { lines[..<max(0, line)].lastIndex { !$0.over } ?? 0 }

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

/// The tracklist of the playing mix and the tunes of the moment. `follow` runs on every position; `tunes` changes only
/// when the next one begins, so the views that show it redraw only then.
@MainActor @Observable
final class MixPlayback {
    var tracklists: [String: MixTracklist] = [:]
    /// The mixes by their track's id, for their pages.
    var mixes: [String: Mix] = [:]
    /// Why a tracklist couldn't load, by its mix.
    var errors: [String: String] = [:]
    /// The long tracks Coral takes for a mix: their albums offer a tracklist.
    var suggested: Set<String> = []
    /// The mixes whose search ended while the app was open, until the user has seen it.
    var found: Set<String> = []
    private(set) var tracklist: MixTracklist?
    /// The step playing, then the tunes played over it.
    private(set) var tunes: [MixTune] = []

    func follow(_ trackId: String?, at position: Double) {
        let list = trackId.flatMap { tracklists[$0] }
        let now = (list?.tunes(at: position) ?? []).map(checked)
        if list != tracklist { tracklist = list }
        if now != tunes { tunes = now }
    }

    /// Design: a tapped Maybe is right. Kept until the app closes; the server isn't told yet.
    private var confirmed: Set<UUID> = []
    func confirm(_ id: UUID) {
        confirmed.insert(id)
        tunes = tunes.map(checked)
    }

    func checked(_ tune: MixTune) -> MixTune {
        var tune = tune
        if confirmed.contains(tune.id) { tune.maybe = false }
        return tune
    }

    #if DEBUG
    /// Design runs: CORAL_DEBUG_MIX is a file with a list of `MixDto`, until the app reads it from the server.
    func loadDesign() {
        let ids = { (name: String) in Set((ProcessInfo.processInfo.environment[name] ?? "").split(separator: ",").map(String.init)) }
        for id in ids("CORAL_DEBUG_MIX_ERROR") { errors[id] = APIError.unreachable.localizedDescription }
        suggested = ids("CORAL_DEBUG_MIX_OFFER"); found = ids("CORAL_DEBUG_MIX_FOUND")
        guard let path = ProcessInfo.processInfo.environment["CORAL_DEBUG_MIX"] else { return }
        do {
            for mix in try JSONDecoder().decode([Mix].self, from: Data(contentsOf: URL(filePath: path))) {
                mixes[mix.track.id] = mix
                if !mix.tunes.isEmpty { tracklists[mix.track.id] = MixTracklist(trackId: mix.track.id, tunes: mix.tunes) }
            }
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
    /// In a double both tunes, for the small bars' one line.
    let title: String
    /// The artist, in a double both.
    let artist: String
    /// The full player's title, in a double the first tune alone.
    let heading: String
    /// The line under it: the artist, in a double "Artist · w/ Artist – Title".
    let detail: String
    /// The heading is "ID - ID".
    var headingUnknown = false
    /// What the heart likes: the track, or in a mix the tune. Nil when the tune isn't in the library.
    var favourite: Favourite?
    struct Favourite: Equatable { let id: String; let server: Bool }
    /// The mix it plays in.
    var mix: String?
    let artwork: Artwork?
    /// What VoiceOver calls the cover.
    let coverName: String
    /// Coral isn't sure of the tune.
    var maybe = false
    /// "ID - ID": nobody knows the tune.
    var unknown = false
    /// The artists the line opens.
    var artists: [TrackArtist] = []
    /// The one Maybe a tap on the pill confirms: it has a single match, and no other tune is in doubt.
    var confirms: UUID?

    /// In a mix "Artist · Mix title".
    var line: String { [artist, mix ?? ""].filter { !$0.isEmpty }.joined(separator: " · ") }

    @MainActor init(_ item: QueueItem) {
        id = item.id; title = item.track.title; artist = item.track.artistLine
        artwork = item.artwork; coverName = item.track.album.name; artists = item.track.creditedArtists
        heading = title; detail = artist
        favourite = Favourite(id: item.track.id, server: item.track.favorited)
    }

    /// `whole`: the tune with all the tunes played over it, also before they start, so the cover stays through the
    /// double. It is the first tune's, else the next one's that has one, else the mix's.
    @MainActor init(_ tune: MixTune, over: [MixTune] = [], whole: [MixTune], in mix: QueueItem, artwork cover: (String) -> Artwork?) {
        let all = [tune] + over
        id = over.last?.id ?? tune.id
        title = all.map(\.name).joined(separator: " w/ ")
        artist = all.map(\.artistLine).filter { !$0.isEmpty }.joined(separator: ", ")
        self.mix = mix.track.title
        heading = tune.name; headingUnknown = tune.unknown
        let second = over.map { t in "w/ " + [t.artistLine, t.name].filter { !$0.isEmpty }.joined(separator: " – ") }
        detail = ([tune.artistLine] + second).filter { !$0.isEmpty }.joined(separator: " · ")
        favourite = tune.track.map { Favourite(id: $0.id, server: $0.favorited) }
        let covered = whole.compactMap { t in t.track.flatMap { cover($0.album.id) }.map { (art: $0, name: t.name) } }.first
        artwork = covered?.art ?? mix.artwork
        coverName = covered?.name ?? mix.track.album.name
        let doubts = all.filter { $0.maybe && !$0.unknown }
        maybe = !doubts.isEmpty; unknown = all.allSatisfy(\.unknown)
        if doubts.count == 1, doubts[0].matches.count == 1 { confirms = doubts[0].id }
        var seen: Set<String> = []
        artists = all.flatMap { $0.track?.artists ?? [] }.filter { seen.insert($0.id).inserted }
    }
}

extension Player {
    /// The tracklist of the playing track, when it is a mix with one.
    var playingMix: MixTracklist? { mix.tracklist?.trackId == current?.track.id ? mix.tracklist : nil }
    /// Where it plays from, at the top of Now playing: in a mix the mix.
    var playingFrom: String { playingMix != nil ? current?.track.title ?? source : source }

    var showing: NowShowing? {
        guard let current else { return nil }
        guard let tune = mix.tunes.first, let list = playingMix else { return NowShowing(current) }
        return NowShowing(tune, over: Array(mix.tunes.dropFirst()), whole: list.whole(tune), in: current) { app?.catalog.artwork($0) }
    }

    /// The covers on either side of the playing one: the tunes around it, or the tracks before and after the mix.
    var showingNeighbours: (previous: NowShowing?, next: NowShowing?) {
        let n = neighbours
        let outside = (previous: n.previous.map { NowShowing($0) }, next: n.next.map { NowShowing($0) })
        guard let current, let list = mixSteps else { return outside }
        let steps = list.steps
        // From the tune, not the position: the player reads this, and would redraw on every position.
        let i = steps.firstIndex { $0.id == mix.tunes.first?.id } ?? -1
        let show = { (i: Int) in 
            steps.indices.contains(i) ? NowShowing(steps[i], whole: list.whole(steps[i]), in: current) { self.app?.catalog.artwork($0) } : nil
        }
        return (show(i - 1) ?? outside.previous, show(i + 1) ?? outside.next)
    }

    /// The tracklist Next and Previous step through. Not in a mix that can't play: there the queue moves on.
    var mixSteps: MixTracklist? {
        guard !canSkipError, let list = mix.tracklist, list.trackId == current?.track.id else { return nil }
        return list
    }
}
