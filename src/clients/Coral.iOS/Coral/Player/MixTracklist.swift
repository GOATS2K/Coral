import Foundation

/// One line of a mix's tracklist. No title: "ID - ID".
typealias MixTune = Components.Schemas.MixTuneDto

extension MixTune: Identifiable {}

extension MixTune {
    /// Nobody knows it.
    var unknown: Bool { track == nil && title == nil }
    var name: String { track?.title ?? title ?? "ID - ID" }
    var artistLine: String { track.map { ArtistRef.line($0.artists) } ?? artist ?? "" }
}

/// A mix's tracklist, and where Next and Previous go in it.
struct MixTracklist: Equatable {
    let trackId: String
    /// The steps only, in order: no "w/" lines.
    let steps: [MixTune]
    /// Every line in order, each "w/" line after the one it plays over.
    let lines: [MixTune]
    /// The start of the last line: the longest time the list shows.
    var lastStart: Int32 { lines.last?.start ?? 0 }
    private var overs: [MixTune] { lines.filter(\.over) }

    /// Nil without lines.
    init?(_ mix: Mix) {
        guard !mix.tunes.isEmpty else { return nil }
        self.init(trackId: mix.track.id, tunes: mix.tunes)
    }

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
    /// Gives a track's tracklist when the track starts (`Tracklists.playing`).
    @ObservationIgnored var find: (String) -> MixTracklist? = { _ in nil }
    @ObservationIgnored private var trackId: String?
    private(set) var tracklist: MixTracklist?
    /// The step playing, then the tunes played over it.
    private(set) var tunes: [MixTune] = []

    /// True when the tunes of the moment changed.
    func follow(_ id: String?, at position: Double) -> Bool {
        if id != trackId {
            trackId = id
            tracklist = id.flatMap(find)
        }
        let now = tracklist?.tunes(at: position) ?? []
        guard now != tunes else { return false }
        tunes = now
        return true
    }

    /// The tracklist loaded or changed while its track plays.
    func replace(_ id: String, with list: MixTracklist?) { if id == trackId, list != tracklist { tracklist = list } }
}

/// What the player shows as playing: the track, or in a mix the tune of the moment.
struct NowShowing: Equatable {
    /// The queue item's id, or the tune's.
    let id: String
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
    /// The one Maybe a tap on the pill confirms: there are no several matches to choose from (an imported line has none),
    /// and no other tune is in doubt.
    var confirms: String?

    /// In a mix "Artist · Mix title".
    var line: String { [artist, mix ?? ""].filter { !$0.isEmpty }.joined(separator: " · ") }

    @MainActor init(_ item: QueueItem) {
        id = item.id.uuidString; title = item.track.title; artist = item.track.artistLine
        artwork = item.artwork; coverName = item.track.album.name; artists = item.track.creditedArtists
        heading = title; detail = artist
        favourite = Favourite(id: item.track.id, server: item.track.favorited)
    }

    /// `whole`: the tune with all the tunes played over it, also before they start, so the cover stays through the
    /// double. It is the first tune's, else the next one's that has one, else the mix's.
    @MainActor init(_ tune: MixTune, over: [MixTune] = [], whole: [MixTune], in mix: QueueItem) {
        let all = [tune] + over
        id = over.last?.id ?? tune.id
        title = all.map(\.name).joined(separator: " w/ ")
        artist = all.map(\.artistLine).filter { !$0.isEmpty }.joined(separator: ", ")
        self.mix = mix.track.title
        heading = tune.name; headingUnknown = tune.unknown
        let second = over.map { t in "w/ " + [t.artistLine, t.name].filter { !$0.isEmpty }.joined(separator: " – ") }
        detail = ([tune.artistLine] + second).filter { !$0.isEmpty }.joined(separator: " · ")
        favourite = tune.track.map { Favourite(id: $0.id, server: $0.favorited) }
        let covered = whole.compactMap { t in t.track?.album.artworks.map { (art: $0, name: t.name) } }.first
        artwork = covered?.art ?? mix.artwork
        coverName = covered?.name ?? mix.track.album.name
        let doubts = all.filter { $0.maybe && !$0.unknown }
        maybe = !doubts.isEmpty; unknown = all.allSatisfy(\.unknown)
        if doubts.count == 1, doubts[0].matches.count <= 1 { confirms = doubts[0].id }
        var seen: Set<String> = []
        artists = all.flatMap { $0.track?.artists ?? [] }.filter { seen.insert($0.id).inserted }
    }
}

extension Player {
    /// The tracklist of the playing track, when it is a mix with one.
    var playingMix: MixTracklist? { mix.tracklist?.trackId == current?.track.id ? mix.tracklist : nil }
    /// The tune the lock screen shows. Nil outside a mix and for "ID - ID": then it shows the track.
    var lockScreenTune: MixTune? { playingMix == nil ? nil : mix.tunes.first.flatMap { $0.unknown ? nil : $0 } }

    /// The position or the track moved. A new tune goes to the lock screen, unless a change under way writes it at its end.
    func followMix() {
        guard mix.follow(current?.track.id, at: position), !holdNowPlaying, !mirroring, let current else { return }
        updateNowPlaying()
        loadArtwork(current)
    }

    func tracklistChanged(_ id: String, to list: MixTracklist?) {
        mix.replace(id, with: list)
        followMix()
    }

    /// Where it plays from, at the top of Now playing: in a mix the mix.
    var playingFrom: String { playingMix != nil ? current?.track.title ?? source : source }

    var showing: NowShowing? {
        guard let current else { return nil }
        guard let tune = mix.tunes.first, let list = playingMix else { return NowShowing(current) }
        return NowShowing(tune, over: Array(mix.tunes.dropFirst()), whole: list.whole(tune), in: current)
    }

    /// The covers on either side of the playing one: the tunes around it, or the tracks before and after the mix.
    var showingNeighbours: (previous: NowShowing?, next: NowShowing?) {
        let n = neighbours
        let outside = (previous: n.previous.map { NowShowing($0) }, next: n.next.map { NowShowing($0) })
        guard let current, let list = mixSteps else { return outside }
        let steps = list.steps
        // From the tune, not the position: the player reads this, and would redraw on every position.
        let i = steps.firstIndex { $0.id == mix.tunes.first?.id } ?? -1
        let show = { (i: Int) in steps.indices.contains(i) ? NowShowing(steps[i], whole: list.whole(steps[i]), in: current) : nil }
        return (show(i - 1) ?? outside.previous, show(i + 1) ?? outside.next)
    }

    /// The tracklist Next and Previous step through. Not in a mix that can't play: there the queue moves on.
    var mixSteps: MixTracklist? { canSkipError ? nil : playingMix }
}
