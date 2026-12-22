import AVFoundation
import AVKit
import SwiftUI

// MARK: Design

#if DEBUG
/// The board for Up next in Now playing: before (the whole queue) and after (only what plays after the playing
/// track), with tracks from the coral test library (Burial, Untrue). ShotCases shoots these cases.
enum UpNextDesign {
    enum Case { case before, after, last, repeatAll, repeatOne }

    static let titles: [(String, Int)] = [
        ("Untitled", 50), ("Archangel", 242), ("Near Dark", 239), ("Ghost Hardware", 297), ("Endorphin", 181),
        ("Etched Headplate", 364), ("In McDonalds", 131), ("Untrue", 381), ("Shell Of Light", 285), ("Dog Shelter", 183),
        ("Homeless", 325), ("UK", 104), ("Raver", 300),
    ]
    static let queue: [QueueItem] = titles.enumerated().map { n, t in
        QueueItem(track: Track(id: "t\(n)", title: t.0, durationInSeconds: Int32(t.1), trackNumber: Int32(n + 1), discNumber: 1,
                               sortIndex: Int32(n), album: .init(id: "a1", name: "Untrue"),
                               artists: [.init(id: "r1", name: "Burial", favorited: false, role: .main)],
                               genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000)),
                  artwork: nil)
    }

    struct Board: View {
        @Environment(Accent.self) private var accent
        @State private var player = Player()
        let c: Case

        /// Track 4 plays; the last track for the empty states; track 12 under Repeat All (only 13 follows).
        private var playing: Int {
            switch c {
            case .before, .after: 3
            case .last, .repeatOne: queue.count - 1
            case .repeatAll: queue.count - 2
            }
        }

        /// The tracks after the playing one, with or without repeat.
        private var rows: [Int] { c == .before ? Array(queue.indices) : Array(playing + 1 ..< queue.count) }

        var body: some View {
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .firstTextBaseline) {
                    Text("Up next").font(.headline)
                    Spacer()
                    Text("See all").font(.subheadline).foregroundStyle(accent.litText)
                }
                .padding(.bottom, 6)
                .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
                // Only with repeat off: with Repeat All or Repeat One on, Up next stays empty under the header.
                if rows.isEmpty, c == .last {
                    Text("This is the last track.")
                        .font(.subheadline).lineSpacing(2).foregroundStyle(accent.secondary).padding(.top, 12)
                }
                ForEach(rows, id: \.self) { i in
                    let q = queue[i]
                    // The number is the track's place in the queue, as before.
                    QueueRow(number: i + 1, title: q.track.title, subtitle: nil, duration: Int(q.track.durationInSeconds),
                             playing: i == playing, played: c == .before && i < playing) {}
                        .modifier(SwipeToRemove(enabled: i != playing) {})
                }
                HStack(alignment: .center) {
                    Text("More like this").font(.headline)
                    Spacer()
                    AutoplayButton()
                }
                .padding(.bottom, 6)
                .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
                .padding(.top, 16)
                Spacer(minLength: 0)
            }
            .padding(.horizontal, 16).padding(.top, 24)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .foregroundStyle(Theme.fg)
            .background { ZStack { Theme.ground; PanelGlass() }.ignoresSafeArea() }
            .environment(player)
            // Repeat on dims the Autoplay switch, as in the app.
            .onAppear { player.repeatMode = c == .repeatAll ? .all : c == .repeatOne ? .one : .off }
        }
    }
}

#Preview("Up next before") { UpNextDesign.Board(c: .before).environment(AppModel()).environment(Accent()) }
#Preview("Up next after") { UpNextDesign.Board(c: .after).environment(AppModel()).environment(Accent()) }
#Preview("Up next last track") { UpNextDesign.Board(c: .last).environment(AppModel()).environment(Accent()) }
#Preview("Up next repeat all") { UpNextDesign.Board(c: .repeatAll).environment(AppModel()).environment(Accent()) }
#Preview("Up next repeat one") { UpNextDesign.Board(c: .repeatOne).environment(AppModel()).environment(Accent()) }
#endif
