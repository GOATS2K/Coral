#if DEBUG
import SwiftUI

/// The lines and cards of a mix's page that a real mix seldom has, with fake data.
enum MixDesign {
    static let track = track("design-mix", "Summer Mix", seconds: 3_600)
    static func track(_ id: String, _ title: String, by artist: String? = nil, seconds: Int32 = 240, artwork: Artwork? = nil, favorited: Bool = false) -> Components.Schemas.TrackDto {
        .init(id: id, title: title, durationInSeconds: seconds, trackNumber: 1, discNumber: 1, sortIndex: 0,
              artists: artist.map { [.init(id: "artist-\($0)", name: $0, favorited: false, role: .main)] } ?? [],
              album: .init(id: "a-\(id)", name: "Album", artists: [], releaseYear: 2020, artworks: artwork, createdAt: .distantPast, favorited: false),
              genres: [], favorited: favorited, format: .init(sampleRate: 44100, bitrate: 1000))
    }
    static func tune(_ start: Int32, _ title: String? = nil, by artist: String? = nil, track: Components.Schemas.TrackDto? = nil,
                     maybe: Bool = false, over: Bool = false, matches: [Components.Schemas.TrackDto] = []) -> MixTune {
        MixTune(id: UUID().uuidString.lowercased(), start: start, end: start, track: track, artist: artist, title: title, maybe: maybe, over: over,
                byUser: false, matches: matches)
    }
    static func mix(_ state: Components.Schemas.MixState = .ready, of track: Components.Schemas.TrackDto = track, tunes: [MixTune] = [], problem: String? = nil) -> Mix {
        Mix(track: track, state: state, revision: 1, edited: false, tunes: tunes, problem: problem)
    }
    static let tunes = [
        tune(0, "Shape Of The Sun", by: "Anile"),
        tune(212, "Clarendon", by: "Breakage"),
        tune(230, "Even If", by: "Calibre", over: true),
        tune(415),
        tune(498, "Last Goodbye", by: "Break", maybe: true),
    ]
    /// Longer than an hour: the times get wider in the middle of the list.
    static let longTunes = [
        tune(0, "Shape Of The Sun", by: "Anile"),
        tune(3420, "Clarendon", by: "Breakage"),
        tune(3510, "Even If", by: "Calibre", over: true),
        tune(3660),
        tune(3915, "Last Goodbye", by: "Break", maybe: true),
    ]
    static let mixes = [
        mix(.waiting),
        mix(.failed),
        mix(.searchFailed),
        mix(problem: "Coral can’t look for tracks right now. Check the server log."),
    ]

    static let matches = [
        track("m1", "Last Goodbye", by: "Break"), track("m2", "Last Goodbye (VIP)", by: "Break"),
        track("m3", "Last Goodbye (Calibre Remix)", by: "Break"),
    ]
    static let choice = tune(1995, track: matches[0], maybe: true, matches: matches)

    enum Offer { case one, two, searching, counting, several, done, nothing }

    /// An album's page with each card of `MixOffer`.
    struct Offers: View {
        let c: Offer
        @State private var app = AppModel()

        var body: some View {
            let two = [Track(MixDesign.track("mix-a", "Summer Mix", seconds: 3_600)), Track(MixDesign.track("mix-b", "Winter Mix", seconds: 3_600))]
            ScrollView { MixOffer(album: "design", tracks: two).padding(.horizontal, 16) }
                .background(Theme.ground)
                .environment(app)
                .onAppear {
                    let searching = { (id: String) in Components.Schemas.MixSummaryDto(trackId: id, state: .searching) }
                    switch c {
                    case .one: app.tracklists.design(suggested: ["mix-a"])
                    case .two: app.tracklists.design(suggested: ["mix-a", "mix-b"])
                    case .searching: app.tracklists.design(listed: [searching("mix-a")])
                    case .counting: app.tracklists.design(listed: [.init(trackId: "mix-a", state: .searching, progress: .init(percent: 45, found: 12))])
                    case .several: app.tracklists.design(listed: [searching("mix-a"), searching("mix-b")])
                    case .done: app.tracklists.design(listed: [.init(trackId: "mix-a", state: .ready)], found: ["mix-a": .init(known: 29, maybe: 5, total: 34)])
                    case .nothing: app.tracklists.design(listed: [.init(trackId: "mix-a", state: .ready)], found: ["mix-a": .init(total: 1)])
                    }
                }
        }
    }

    struct Board: View {
        var tunes = MixDesign.tunes
        @State private var player = Player()
        var body: some View {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    VStack(spacing: 0) {
                        ForEach(Array(tunes.enumerated()), id: \.element.id) { i, tune in
                            MixTuneRow(tune: tune, playing: i == 3, played: false, line: i != 1, lastStart: tunes.last?.start ?? 0, countMatches: true) {}
                        }
                    }
                    ForEach(Array(mixes.enumerated()), id: \.offset) { _, mix in MixCard(mix, progress: nil) {} }
                }
                .padding(16)
            }
            .background(Theme.ground)
            .environment(player)
        }
    }
}

#Preview("Mix, lines and cards") { MixDesign.Board().environment(AppModel()).environment(Accent()) }
#Preview("Mix over an hour") { MixDesign.Board(tunes: MixDesign.longTunes).environment(AppModel()).environment(Accent()) }
#Preview("Album, one offer") { MixDesign.Offers(c: .one).environment(Player()).environment(Accent()) }
#Preview("Choose track") { ChooseTrackSheet(tune: MixDesign.choice) { _ in }.environment(AppModel()).environment(Accent()) }
#endif
