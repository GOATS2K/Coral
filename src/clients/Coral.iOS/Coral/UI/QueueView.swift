import SwiftUI

/// R36 Queue: the whole queue as a playlist, opened from "See all" on Up next. The queue's mosaic heads the list
/// and scrolls away with it; press and hold a song to move it, swipe it to remove it.
struct QueueView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    /// R64QueueScrolled: the art has scrolled away, so the compact bar shows (Now playing sets the status bar from it).
    @Binding var compact: Bool
    let close: () -> Void
    /// Glass after the last row: enough to fill the screen when the queue is short, else room for the bottom fade.
    @State private var tail: CGFloat = 190
    @AccessibilityFocusState private var similarFocus: String?
    private static let scrim = Color(UIColor(hex: 0x080A0E))

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            ZStack(alignment: .topLeading) {
                Wash(colors: accent.colors, glow: app.api?.url(player.current?.artwork?.medium),
                     height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom)
                    .ignoresSafeArea()
                List {
                    // R36Queue / R64QueueScrolled: the mosaic is the page's header and scrolls away with the rows,
                    // so every row sits over the Wash and its glass reads the same.
                    Mosaic(artworks: mine.map(\.element.artwork)).frame(width: w, height: w).clipped()
                        .listRowBackground(Color.clear).listRowInsets(EdgeInsets()).listRowSeparator(.hidden)
                        .accessibilityHidden(true)
                    header.listRowBackground(PanelGlass()).listRowSeparator(.hidden)
                    // The user's queue; autoplayed tracks (R56) live in More like this below.
                    ForEach(Array(mine.enumerated()), id: \.element.element.id) { n, e in
                        row(e.offset, n, e.element).listRowBackground(PanelGlass()).listRowSeparator(.hidden)
                    }
                    .onMove { player.move(fromOffsets: $0, toOffset: $1) }
                    // R56QueueAutoplay: More like this with its ∞ switch; no handles, swipe skips, ··· moves into the queue.
                    // R82: offline, More like this is hidden here too.
                    if !app.offline {
                    similarHeader.listRowBackground(PanelGlass()).listRowSeparator(.hidden)
                    ForEach(player.shownRecommendations) { t in
                        similarRow(t).listRowBackground(PanelGlass()).listRowSeparator(.hidden)
                            .accessibilityFocused($similarFocus, equals: t.id)
                    }
                    if player.canShowMore {
                        // R70 on R57QueueSimilarMenu: the same Show more.
                        ShowMorePill(loading: !player.recommendationsLoaded) {
                            let first = player.shownRecommendations.count
                            player.showMoreRecommendations()
                            let next = player.shownRecommendations
                            if next.count > first { DispatchQueue.main.async { similarFocus = next[next.startIndex + first].id } }
                        }
                        // R79: 16pt below the pill too, then the glass tail.
                        .padding(.bottom, 16)
                        .listRowInsets(EdgeInsets(top: 0, leading: 16, bottom: 0, trailing: 16))
                        .listRowBackground(PanelGlass()).listRowSeparator(.hidden)
                    }
                    }
                    // The glass runs on past the last song so the panel reaches the bottom of the screen.
                    Color.clear.frame(height: tail).listRowBackground(PanelGlass()).accessibilityHidden(true)
                }
                .listStyle(.plain)
                .scrollContentBackground(.hidden)
                .scrollIndicators(.hidden)
                .listRowSeparator(.hidden)
                .environment(\.defaultMinListRowHeight, 0)
                .contentMargins(.top, 0, for: .scrollContent)
                .ignoresSafeArea(edges: .top)
                // The rows' height, without the art and the tail, decides how much glass follows them.
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentSize.height } action: { _, h in
                    let rows = h - tail - w
                    let want = max(190, geo.size.height + geo.safeAreaInsets.top - w - rows)
                    if abs(want - tail) > 1 { tail = want }
                }
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, y in
                    let c = y > w - 91
                    if c != compact { withAnimation(.easeOut(duration: 0.18)) { compact = c } }
                }
                LinearGradient(stops: [.init(color: Self.scrim.opacity(0.66), location: 0), .init(color: Self.scrim.opacity(0.46), location: 0.32),
                                       .init(color: Self.scrim.opacity(0.18), location: 0.66), .init(color: Self.scrim.opacity(0), location: 1)],
                               startPoint: .top, endPoint: .bottom)
                    .frame(height: 170).ignoresSafeArea(edges: .top).allowsHitTesting(false).accessibilityHidden(true)
                VStack {
                    Spacer()
                    LinearGradient(stops: [.init(color: Theme.ground.opacity(0), location: 0), .init(color: Theme.ground.opacity(0.7), location: 0.55),
                                           .init(color: Theme.ground.opacity(0.9), location: 1)], startPoint: .top, endPoint: .bottom)
                        .frame(height: 190)
                }
                .ignoresSafeArea(edges: .bottom).allowsHitTesting(false).accessibilityHidden(true)
                if compact {
                    // R64QueueScrolled / Light: a frosted 91pt bar (status bar included), a plain chevron, "Queue" inline.
                    ZStack(alignment: .bottom) {
                        Rectangle().fill(.ultraThinMaterial)
                            .overlay(Color(UIColor(hex: scheme == .light ? 0xECF1F6 : 0x0F1318, alpha: scheme == .light ? 0.78 : 0.72)))
                            .overlay(alignment: .bottom) { (scheme == .light ? Color(UIColor(hex: 0x111821, alpha: 0.12)) : Color.white.opacity(0.14)).frame(height: 0.5) }
                            .ignoresSafeArea(edges: .top)
                        Text("Queue").font(.headline).frame(maxWidth: .infinity).frame(height: 44).accessibilityAddTraits(.isHeader)
                    }
                    .frame(height: 44)
                    .transition(.opacity)
                }
                Button(action: close) {
                    // R36QueueLight: a light glass circle with an ink chevron.
                    if compact {
                        Image(systemName: "chevron.left").font(.system(size: 19, weight: .medium))
                            .foregroundStyle(scheme == .light ? Color(UIColor(hex: 0x111821)) : Color(UIColor(hex: 0xF4F6F8)))
                            .frame(width: 44, height: 44)
                    } else if scheme == .light {
                        Image(systemName: "chevron.left").font(.system(size: 19, weight: .medium)).foregroundStyle(Color(UIColor(hex: 0x111821)))
                            .frame(width: 44, height: 44)
                            .background(Circle().fill(.ultraThinMaterial).overlay(Circle().fill(Color(UIColor(hex: 0xE3E9EF, alpha: 0.58)))))
                    } else {
                        OverArtIcon(symbol: "chevron.left")
                    }
                }
                    .buttonStyle(IconButtonStyle()).accessibilityLabel("Back to now playing")
                    .padding(.leading, compact ? 8 : 16).padding(.top, 3)
            }
        }
        .foregroundStyle(Theme.fg)
    }

    private var mine: [(offset: Int, element: QueueItem)] { player.queue.enumerated().filter { !$0.element.auto }.map { ($0.offset, $0.element) } }

    private var similarHeader: some View {
        HStack {
            Text("More like this").font(.headline)
            Spacer()
            AutoplayButton()
        }
        .padding(.top, 20).padding(.bottom, 6)
        .overlay(alignment: .bottom) { QueueColor.headerLine.frame(height: 1) }
        .listRowInsets(EdgeInsets(top: 0, leading: 16, bottom: 0, trailing: 16))
    }

    private func similarRow(_ t: Track) -> some View {
        let playing = player.current?.auto == true && player.current?.track.id == t.id
        return HStack(spacing: 4) {
            Button { player.playRecommendation(t) } label: {
                HStack(spacing: 12) {
                    Cover(url: app.api?.url(app.artwork(t.album.id)?.small), radius: 6).frame(width: 40, height: 40)
                        .overlay { if playing { ArtPlayingBars(radius: 6) } }
                    VStack(alignment: .leading, spacing: 0) {
                        Text(t.title).font(.callout.weight(playing ? .semibold : .regular))
                            .foregroundStyle(playing ? accent.litText : Theme.fg).lineLimit(1)
                        Text(t.artistLine).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                    }
                    Spacer(minLength: 0)
                }
                .padding(.vertical, 6).frame(minHeight: 56).contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
            Menu {
                // R57QueueSimilarMenu: the whole track menu.
                TrackMenuItems(track: t)
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(playing ? accent.playingDots : accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, -10)
            .accessibilityLabel("More options for \(t.title)")
        }
        .overlay(alignment: .bottom) { QueueColor.rowLine.frame(height: 1) }
        .listRowInsets(EdgeInsets(top: 0, leading: 16, bottom: 0, trailing: 16))
        .accessibilityAddTraits(playing ? .isSelected : [])
        .modifier(SwipeToRemove(enabled: !playing, queue: true, actionName: "Skip this recommendation") {
            withAnimation(Theme.ease) { player.skipRecommendation(t) }
        })
    }

    private var header: some View {
        let light = scheme == .light
        let mine = mine
        let total = mine.reduce(0) { $0 + Int($1.element.track.durationInSeconds) }
        return VStack(alignment: .leading, spacing: 0) {
            Text("Queue").font(.title.weight(.bold)).tracking(-0.5)
            // final46 addendum: nothing to time shows no length, never "0 sec".
            Text(total > 0 ? "\(plural(mine.count, "track")) · \(durationText(total))" : plural(mine.count, "track"))
                .font(.footnote).monospacedDigit().foregroundStyle(accent.secondary).padding(.top, 4)
                .accessibilityLabel(total > 0 ? "\(plural(mine.count, "track")), \(durationText(total, spoken: true))" : plural(mine.count, "track"))
            HStack(spacing: 8) {
                // R68 (QA ruling): the queue is always the playing context, so the pill shows Pause while playing
                // and Play while paused, which resumes in place rather than restarting from the top.
                let pause = player.current != nil && !player.paused
                Button {
                    if player.current != nil { player.toggle() } else { player.shuffle = false; player.jump(to: 0) }
                } label: {
                    HStack(spacing: 8) { Image(systemName: pause ? "pause.fill" : "play.fill").font(.footnote); Text(pause ? "Pause" : "Play") }
                        .foregroundStyle(Theme.onCoral)
                        .modifier(PagePill())
                        .background(Capsule().fill(accent.coral).shadow(color: accent.coralGlow, radius: 9, y: 6))
                }
                .buttonStyle(PressStyle()).accessibilityLabel(pause ? "Pause the queue" : "Play the queue")
                Button {
                    player.shuffleAll()
                } label: {
                    HStack(spacing: 8) { Image(systemName: "shuffle").font(.subheadline.weight(.medium)); Text("Shuffle") }
                        .modifier(PagePill())
                        .background(Capsule().fill(PagePill.glass(light)))
                        .overlay(Capsule().strokeBorder(PagePill.glassEdge(light), lineWidth: 1))
                }
                .buttonStyle(PressStyle()).accessibilityLabel("Shuffle the queue")
                Button { withAnimation(Theme.ease) { player.clearQueue() } } label: {
                    Text("Clear").font(.headline).padding(.horizontal, 18).frame(height: 44)
                        .background(Capsule().fill(PagePill.glass(light)))
                        .overlay(Capsule().strokeBorder(PagePill.glassEdge(light), lineWidth: 1))
                }
                .buttonStyle(PressStyle()).accessibilityLabel("Clear the queue")
            }
            .padding(.top, 14)
        }
        .padding(.top, 22).padding(.bottom, 12)
        .frame(maxWidth: .infinity, alignment: .leading)
        .overlay(alignment: .bottom) { QueueColor.rowLine.frame(height: 1) }
        .listRowInsets(EdgeInsets(top: 0, leading: 16, bottom: 0, trailing: 16))
    }

    /// `i` is the track's place in the player's queue, `n` its place in the list (moves count listed tracks).
    private func row(_ i: Int, _ n: Int, _ q: QueueItem) -> some View {
        let playing = i == player.index
        return Button { player.jump(to: i) } label: {
            HStack(spacing: 12) {
                Cover(url: app.api?.url(q.artwork?.small), radius: 6).frame(width: 40, height: 40)
                    .overlay { if playing { ArtPlayingBars(radius: 6) } }
                VStack(alignment: .leading, spacing: 0) {
                    Text(q.track.title).font(.callout.weight(playing ? .semibold : .regular))
                        .foregroundStyle(playing ? accent.litText : Theme.fg).lineLimit(1)
                    Text(q.track.artistLine).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                }
                Spacer(minLength: 0)
                ReorderHandle().stroke(accent.secondary, style: StrokeStyle(lineWidth: 2, lineCap: .round)).frame(width: 22, height: 22)
                    .frame(width: 44, height: 44).padding(.trailing, -12)
                    .accessibilityHidden(true)
            }
            .padding(.vertical, 6).frame(minHeight: 56)
            .contentShape(Rectangle())
            .overlay(alignment: .bottom) { QueueColor.rowLine.frame(height: 1) }
        }
        .buttonStyle(RowStyle())
        .listRowInsets(EdgeInsets(top: 0, leading: 16, bottom: 0, trailing: 16))
        .accessibilityLabel("\(q.track.title), \(q.track.artistLine)")
        .accessibilityAddTraits(playing ? .isSelected : [])
        .accessibilityAction(named: "Move up") { if n > 0 { player.move(fromOffsets: [n], toOffset: n - 1) } }
        .accessibilityAction(named: "Move down") { if n + 1 < mine.count { player.move(fromOffsets: [n], toOffset: n + 2) } }
        .modifier(SwipeToRemove(enabled: !playing, queue: true) { withAnimation(Theme.ease) { player.remove(atOffsets: [i]) } })
    }
}

/// Swipe a row left to show a red Remove block; a long swipe removes it straight away. R36UpNextSwipe: 96pt with
/// "Remove" in 15/600. R36QueueSwipe: 104pt, a trash icon over "Remove" in 13/600, running out to the screen edge.
/// The swipe is a UIKit pan that only starts on a sideways move, so vertical scrolling is untouched and the row's
/// tap is cancelled once the swipe begins (a SwiftUI drag let the tap through).
struct SwipeToRemove: ViewModifier {
    static let red = Color(UIColor(hex: 0xC4343F))
    let enabled: Bool
    var queue = false
    /// R64PlaylistsSwipe: the row moves 88pt; the 104pt block includes the 16pt margin; #B8333D on light.
    var playlist = false
    /// R20Sessions reuses the Up next block as "Sign out".
    var title = "Remove"
    var actionName = "Remove from the queue"
    let remove: () -> Void
    @State private var x: CGFloat = 0
    @State private var open = false
    private var width: CGFloat { playlist ? 88 : queue ? 104 : 96 }
    private var red: Color { playlist ? Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0xB8333D) : UIColor(hex: 0xC4343F) }) : Self.red }
    private var bleed: CGFloat { queue ? 16 : 0 }

    /// One structure whether or not it's enabled: switching branches gave the row a new identity whenever the
    /// playing track moved, which reset the row's R78 fade (QA on 36b2651).
    func body(content: Content) -> some View {
            content.offset(x: x)
            .background(alignment: .trailing) {
                if enabled { Button { withAnimation(Theme.ease) { x = 0; open = false; remove() } } label: {
                    Group {
                        if queue {
                            VStack(spacing: 2) {
                                Image(systemName: "trash").font(.system(size: 18))
                                Text(title).font(.footnote.weight(.semibold))
                            }
                        } else {
                            Text(title).font(.subheadline.weight(.semibold))
                        }
                    }
                    .foregroundStyle(.white).lineLimit(1).fixedSize()
                    // R64PlaylistsSwipe: 88pt of red at the screen edge (the board clips the block's last 16pt).
                    .frame(width: x < 0 ? -x + (playlist ? 0 : bleed) : 0, alignment: .center).frame(maxHeight: .infinity)
                    .clipped()
                    .background(red)
                }
                .buttonStyle(.plain)
                .padding(.trailing, -bleed)
                .accessibilityHidden(true) }
            }
            // The row slides under its own edge; the queue's block runs on to the screen edge.
            // R64PlaylistsSwipe: the sliding row runs on past the left margin to the screen edge too.
            .mask(Rectangle().padding(.trailing, -bleed).padding(.leading, playlist ? -16 : 0))
            .gesture(SidewaysPan { t in
                guard enabled else { return }
                x = min(0, (open ? -width : 0) + t)
            } ended: { t in
                guard enabled else { return }
                let end = (open ? -width : 0) + t
                withAnimation(Theme.ease) {
                    if end < -width * 2 { x = 0; open = false; remove() } else { open = end < -width / 2; x = open ? -width : 0 }
                }
            })
            .accessibilityActions { if enabled { Button(actionName, action: remove) } }
            .onChange(of: enabled) { _, on in if !on { x = 0; open = false } }
    }
}

/// A pan that begins only when the finger moves more sideways than up or down.
private struct SidewaysPan: UIGestureRecognizerRepresentable {
    let changed: (CGFloat) -> Void
    let ended: (CGFloat) -> Void

    func makeUIGestureRecognizer(context: Context) -> UIPanGestureRecognizer {
        let g = UIPanGestureRecognizer()
        g.delegate = context.coordinator
        return g
    }

    func handleUIGestureRecognizerAction(_ g: UIPanGestureRecognizer, context: Context) {
        let t = g.translation(in: g.view).x
        switch g.state {
        case .changed: changed(t)
        case .ended, .cancelled, .failed: ended(t)
        default: break
        }
    }

    func makeCoordinator(converter: CoordinateSpaceConverter) -> Coordinator { Coordinator() }

    final class Coordinator: NSObject, UIGestureRecognizerDelegate {
        func gestureRecognizerShouldBegin(_ g: UIGestureRecognizer) -> Bool {
            guard let pan = g as? UIPanGestureRecognizer else { return false }
            let v = pan.velocity(in: pan.view)
            return abs(v.x) > abs(v.y) * 1.2
        }
    }
}

/// R36's reorder handle: two 14pt lines, 6pt apart, stroke 2.
private struct ReorderHandle: Shape {
    func path(in r: CGRect) -> Path {
        let s = r.width / 24
        return Path { p in
            for y in [9.0, 15.0] {
                p.move(to: CGPoint(x: r.minX + 5 * s, y: r.minY + y * s))
                p.addLine(to: CGPoint(x: r.minX + 19 * s, y: r.minY + y * s))
            }
        }
    }
}

/// R36QueueLight's lines: the one above the list is white .8 on light, the row lines ink .056; Theme.line on dark.
enum QueueColor {
    static let headerLine = Color(UIColor { $0.userInterfaceStyle == .light ? .white.withAlphaComponent(0.8) : UIColor(Theme.line) })
    static let rowLine = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.056) : UIColor(Theme.line) })
}
