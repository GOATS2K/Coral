#if DEBUG
import SwiftUI

/// The lines and cards of a mix's page that a real mix seldom has, with fake data.
enum MixDesign {
    static let track = track("design-mix", "Summer Mix", seconds: 3_600)
    static func track(_ id: String, _ title: String, seconds: Int32 = 240, artwork: Artwork? = nil, favorited: Bool = false) -> Components.Schemas.TrackDto {
        .init(id: id, title: title, durationInSeconds: seconds, trackNumber: 1, discNumber: 1, sortIndex: 0, artists: [],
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

    struct Board: View {
        var tunes = MixDesign.tunes
        @State private var player = Player()
        var body: some View {
            ScrollView {
                VStack(alignment: .leading, spacing: 12) {
                    VStack(spacing: 0) {
                        ForEach(Array(tunes.enumerated()), id: \.element.id) { i, tune in
                            MixTuneRow(tune: tune, playing: i == 3, played: false, line: i != 1, lastStart: tunes.last?.start ?? 0) {}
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
#endif
