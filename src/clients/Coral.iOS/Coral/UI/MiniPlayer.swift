import SwiftUI

/// The tab bar's accessory: the system draws the Liquid Glass capsule around it.
/// Mini player: playing / paused with a 2pt progress line along the pill's top edge, loading (a glow sweeps the
/// line and a ring replaces Pause; tapping it still pauses), and can't play (art greyed, subtitle in coral, Play
/// disabled, the player moves on by itself).
struct MiniPlayer: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(RemoteControl.self) private var remote
    @Environment(Accent.self) private var accent

    var body: some View {
        let item = player.showing
        let failed = player.error != nil && player.canSkipError
        HStack(spacing: 10) {
            Button { app.nav.nowPlayingOpen = true } label: {
                HStack(spacing: 10) {
                    Cover(url: app.api?.url(item?.artwork?.small), radius: 8).frame(width: 34, height: 34)
                        .grayscale(failed ? 1 : 0).opacity(failed ? 0.5 : 1)
                    VStack(alignment: .leading, spacing: 0) {
                        Text(item?.title ?? "").font(.subheadline.weight(.semibold)).lineLimit(1)
                            .foregroundStyle(item?.unknown == true ? Theme.accessoryDim : Theme.fg)
                        // The artist line stays even while another device
                        // plays; the device shows only in Now Playing's Play on button and sheet (and VoiceOver).
                        HStack(spacing: 6) {
                            // The pill never makes the line taller.
                            if item?.maybe == true, !failed { MaybePill().padding(.vertical, -2) }
                            Text(failed ? "Can’t play this track · skipping" : item?.line ?? "").font(.caption)
                                .foregroundStyle(failed ? coral : Theme.accessoryDim).lineLimit(1)
                        }
                    }
                    Spacer(minLength: 0)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(.plain)
            .accessibilityShowsLargeContentViewer { Text(item?.title ?? "") }
            .accessibilityLabel(remote.playingOn.map { "\(item?.title ?? ""), playing on \($0.name)" } ?? "Open now playing")
            if player.buffering, !player.paused, !failed {
                Button { player.toggle() } label: {
                    Spinner(ring: Self.track, head: Theme.fg, diameter: 15.6, line: 2.2).frame(width: 40, height: 40)
                }
                .buttonStyle(IconButtonStyle())
                .accessibilityLabel("Loading. Pause")
            } else {
                IconButton(symbol: player.paused ? "play.fill" : "pause.fill", size: 20, box: 40, label: player.paused ? "Play" : "Pause") { player.toggle() }
                    .disabled(failed).opacity(failed ? 0.35 : 1)
            }
            IconButton(symbol: "forward.end.fill", size: 20, box: 40, label: "Next track") { player.next() }
        }
        // iOS gives the bar one height: the text stops growing where two lines fill it.
        .dynamicTypeSize(...DynamicTypeSize.xxLarge)
        .padding(.leading, 14).padding(.trailing, 10)
        .frame(maxHeight: .infinity)
        .overlay(alignment: .top) { MiniProgress(failed: failed) }
        .gesture(DragGesture(minimumDistance: 12).onEnded { v in if v.translation.height < -30 { app.nav.nowPlayingOpen = true } })
    }

    /// #FF8A7F on dark; on light the cover's accent at 35% saturation. The track is white .2 / ink .2.
    private var coral: Color { accent.progress }
    static let track = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.2) : UIColor(white: 1, alpha: 0.2) })
}

/// The mini player's 2pt line, 24pt in from each end of the pill's straight top edge; empty while loading or failed.
/// A view of its own: it reads the position, so only the line redraws as the track plays.
private struct MiniProgress: View {
    let failed: Bool
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent

    var body: some View {
        let coral = accent.progress
        let p = failed || player.duration <= 0 ? 0 : min(1, max(0, player.position / player.duration))
        return GeometryReader { g in
            ZStack(alignment: .leading) {
                MiniPlayer.track
                coral.frame(width: g.size.width * p)
                if player.buffering, !failed { BufferSweep(color: coral.opacity(0.55)) }
            }
            .clipShape(RoundedRectangle(cornerRadius: 1))
        }
        .frame(height: 2)
        .padding(.horizontal, 24)
        .accessibilityElement()
        .accessibilityLabel("Track progress")
        .accessibilityValue("\(Int(p * 100)) percent")
    }
}

// MARK: Design

#if DEBUG
/// The mini player in the tab bar, with a track from the coral test library (Burial, Untrue) and a fake player.
/// ShotCases shoots these cases.
enum MiniPlayerDesign {
    enum Case { case playing, paused, loading, failed }

    @MainActor static func player(_ c: Case) -> Player {
        let player = Player()
        let item = UpNextDesign.queue[3]
        player.mirror(.init(items: [item], index: 0, playing: c != .paused, position: 105, shuffle: false, unshuffled: [],
                            repeatMode: .off, autoplay: false, context: nil, source: "Design"))
        switch c {
        case .playing, .paused: break
        case .loading: player.handleForTesting(.buffering(true))
        case .failed: player.handleForTesting(.endFile(error: "design"))
        }
        // mpv's own first events (paused, position 0) arrive later; a player in remote mode leaves them out.
        player.remote = { _ in }
        return player
    }

    struct Board: View {
        @State private var player: Player
        @State private var remote: RemoteControl

        init(c: Case) {
            let player = MiniPlayerDesign.player(c)
            _player = State(initialValue: player)
            _remote = State(initialValue: RemoteControl(player: player))
        }

        var body: some View {
            TabView {
                ForEach(Section.bar, id: \.self) { s in
                    Tab(s.title, image: s.tabImage + (s == Section.bar.first ? "-on" : "")) { Theme.ground.ignoresSafeArea() }
                }
            }
            .tabViewBottomAccessory { MiniPlayer() }
            .modifier(ChromeTint())
            .environment(player)
            .environment(remote)
        }
    }
}

#Preview("Mini player playing") { MiniPlayerDesign.Board(c: .playing).environment(AppModel()).environment(Accent()) }
#Preview("Mini player paused") { MiniPlayerDesign.Board(c: .paused).environment(AppModel()).environment(Accent()) }
#Preview("Mini player loading") { MiniPlayerDesign.Board(c: .loading).environment(AppModel()).environment(Accent()) }
#Preview("Mini player can't play") { MiniPlayerDesign.Board(c: .failed).environment(AppModel()).environment(Accent()) }
#endif
