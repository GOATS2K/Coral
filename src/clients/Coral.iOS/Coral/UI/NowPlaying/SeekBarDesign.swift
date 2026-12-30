#if DEBUG
import SwiftUI

/// The seek bar with the loaded part (task 580): the real SeekBar with fake players, on the Wash of a light and a dark
/// cover from the coral test library. ShotCases shoots these cases.
enum SeekBarDesign {
    struct Cover {
        let track: Track
        let colors: CoverColors
        /// Children of Zeus, Travel Light: a pale blue cover.
        static let light = Cover(track: SeekBarDesign.track("Slow Down", by: "Children of Zeus", seconds: 274),
                                 colors: CoverColors(hue: 191, saturation: 0.45, meanLuminance: 0.71))
        /// Submorphics, Kodak Dreams: a dark blue cover.
        static let dark = Cover(track: SeekBarDesign.track("Luminosity", by: "Submorphics", seconds: 280),
                                colors: CoverColors(hue: 241, saturation: 0.52, meanLuminance: 0.1))
    }

    enum Moment: String, CaseIterable {
        case early = "Early on, a little loaded"
        case half = "Half loaded"
        case waiting = "The music waits"
        case middle = "Dragging back, after a jump ahead"
        case full = "Fully loaded, or downloaded"
        case mix = "A mix"
    }

    static func track(_ title: String, by artist: String, seconds: Int32) -> Track {
        Track(id: "seek-\(title)", title: title, durationInSeconds: seconds, trackNumber: 1, discNumber: 1, sortIndex: 0,
              album: .init(id: "seek-album", name: title), artists: [.init(id: "seek-artist", name: artist, favorited: false, role: .main)],
              genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000))
    }

    /// We Are 21 Continuous Mix 1: an hour, with a tune every few minutes.
    static let mixTrack = track("We Are 21 Continuous Mix (Continuous Mix 1)", by: "Various Artists", seconds: 3_619)
    static let mixStarts: [Int32] = [0, 190, 372, 610, 795, 1_040, 1_228, 1_450, 1_690, 1_902, 2_140, 2_330, 2_561, 2_790, 3_015, 3_260, 3_440]

    /// `loads` false: the seek bar as it is today.
    @MainActor static func player(_ moment: Moment, _ cover: Cover, loads: Bool) -> Player {
        let (position, part): (Double, ClosedRange<Double>) = switch moment {
        case .early: (12, 0...48)
        case .half: (62, 0...140)
        case .waiting: (96, 0...112)
        case .middle: (70, 140...212)
        case .full: (62, 0...Double(cover.track.durationInSeconds))
        case .mix: (900, 0...1_980)
        }
        let player = Player()
        let track = moment == .mix ? mixTrack : cover.track
        if moment == .mix {
            let list = MixTracklist(trackId: track.id, tunes: mixStarts.map { MixDesign.tune($0, "Tune") })
            player.mix.find = { _ in list }
        }
        player.mirror(.init(items: [QueueItem(track: track, artwork: nil)], index: 0, playing: true, position: position, shuffle: false,
                            unshuffled: [], repeatMode: .off, autoplay: false, context: nil, source: "Design"))
        player.loadedPart = loads ? part : nil
        player.buffering = moment == .waiting
        // mpv's own first events (paused, position 0) arrive later; a player in remote mode leaves them out.
        player.remote = { _ in }
        return player
    }

    struct Board: View {
        let look: LoadedLook
        let players: [(moment: Moment, player: Player)]
        @State private var accent: Accent

        init(_ cover: Cover, look: LoadedLook = .neutral, loads: Bool = true) {
            self.look = look
            players = Moment.allCases.map { ($0, SeekBarDesign.player($0, cover, loads: loads)) }
            let a = Accent()
            a.set(colors: cover.colors)
            _accent = State(initialValue: a)
        }

        var body: some View {
            VStack(alignment: .leading, spacing: 26) {
                ForEach(players, id: \.moment) { p in
                    VStack(alignment: .leading, spacing: 4) {
                        Text(p.moment.rawValue).font(.footnote).foregroundStyle(accent.secondary)
                        SeekBar(loadedLook: look).environment(p.player)
                    }
                }
            }
            .padding(.horizontal, 24)
            .frame(maxWidth: .infinity, maxHeight: .infinity)
            .background { Wash(glow: nil, height: 844).ignoresSafeArea() }
            .foregroundStyle(Theme.fg)
            .environment(\.dotGridPhase, 0)
            .environment(\.sweepPhase, 0.7)
            .environment(accent)
        }
    }
}

#Preview("Seek bar, light cover") { SeekBarDesign.Board(.light).environment(AppModel()) }
#Preview("Seek bar, dark cover") { SeekBarDesign.Board(.dark).environment(AppModel()) }
#Preview("Seek bar, light cover, light") { SeekBarDesign.Board(.light).environment(AppModel()).preferredColorScheme(.light) }
#Preview("Seek bar, dark cover, light") { SeekBarDesign.Board(.dark).environment(AppModel()).preferredColorScheme(.light) }
#Preview("Seek bar in accent, light cover") { SeekBarDesign.Board(.light, look: .accent).environment(AppModel()) }
#Preview("Seek bar in accent, dark cover") { SeekBarDesign.Board(.dark, look: .accent).environment(AppModel()) }
#endif
