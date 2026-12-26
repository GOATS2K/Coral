#if DEBUG
import SwiftUI

/// The lines and cards of a mix's page that a real mix seldom has, with fake data.
enum MixDesign {
    static let track = Track(id: "design-mix", title: "Summer Mix", durationInSeconds: 3_600, trackNumber: 1, discNumber: 1, sortIndex: 0,
                             album: .init(id: "design-album", name: "Summer Mix"), artists: [], genres: [], favorited: false,
                             format: .init(sampleRate: 44100, bitrate: 1000))
    static let tunes = [
        MixTune(start: 0, artist: "Anile", title: "Shape Of The Sun"),
        MixTune(start: 212, artist: "Breakage", title: "Clarendon"),
        MixTune(start: 230, artist: "Calibre", title: "Even If", over: true),
        MixTune(start: 415),
        MixTune(start: 498, artist: "Break", title: "Last Goodbye", maybe: true),
    ]
    static let mixes = [
        Mix(track: track, state: .waiting),
        Mix(track: track, state: .failed),
        Mix(track: track, state: .searchFailed),
        Mix(track: track, problem: "Coral can’t look for tracks right now. Check the server log."),
    ]

    struct Board: View {
        @State private var player = Player()
        var body: some View {
            VStack(alignment: .leading, spacing: 12) {
                VStack(spacing: 0) {
                    ForEach(Array(tunes.enumerated()), id: \.element.id) { i, tune in
                        MixTuneRow(tune: tune, playing: i == 3, played: false, line: i != 1) {}
                    }
                }
                ForEach(Array(mixes.enumerated()), id: \.offset) { _, mix in MixCard(mix) {} }
            }
            .padding(16)
            .frame(maxHeight: .infinity, alignment: .top)
            .background(Theme.ground)
            .environment(player)
        }
    }
}

#Preview("Mix, lines and cards") { MixDesign.Board().environment(AppModel()).environment(Accent()) }
#endif
