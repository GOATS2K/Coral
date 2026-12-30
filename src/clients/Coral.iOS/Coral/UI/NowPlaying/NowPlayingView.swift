import AVFoundation
import AVKit
import SwiftUI

/// Now playing: the cover inset 24pt from the edges, then the title, seek bar and controls on the cover's Wash, then
/// one continuous list (Up next, then More like this). Scrolling up turns the top bar into a compact header; pull down
/// to close.
struct NowPlayingView: View {
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(RemoteControl.self) private var remote
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    /// Scroll offset lives outside the view's state so scrolling only redraws what depends on it.
    @State private var offset = SheetScroll()
    @State private var scrolled = false
    /// The cover has scrolled up under the top bar: the bar gets the art scrim and light glyphs.
    @State private var artUnderBar = false
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    /// A More like this tap: the compact bar's art slot, and a copy of a tapped recommendation's cover flying to it.
    @State private var barArt: CGRect = .zero
    @State private var flight: CoverFlight.Request?
    /// The old cover stays in the compact bar until the flying copy has landed on it.
    @State private var barHold: URL?
    /// The tapped row stays put while the player changes track (its y in the player when tapped).
    @State private var anchor: (id: String, y: CGFloat)?
    @AccessibilityFocusState private var similarFocus: String?
    @State private var scroll = ScrollPosition(edge: .top)
    @State private var menuOpen = false
    @State private var playOnOpen = false
    @State private var queueOpen = false
    @State private var queueCompact = false
    @State private var eqOpen = false
    /// The AirPlay speaker the music is playing on, if any.
    @State private var elsewhere = PlayOn.elsewhere()

    private var light: Bool { scheme == .light }

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            ZStack(alignment: .top) {
                Wash(glow: app.api?.url(player.showing?.artwork?.medium), height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom,
                     settle: flight != nil || barHold != nil ? MoreLikeThisTap.settle : nil)
                    // The Queue and the Equaliser cover it but leave it in the window: stop its dot grid.
                    .environment(\.dotGridPaused, queueOpen || eqOpen)
                    .ignoresSafeArea()
                ScrollView(showsIndicators: false) {
                    VStack(spacing: 0) {
                        art(w).padding(.top, Self.barHeight + 12)
                        panel
                    }
                    // Inside the scroll view, so it can find it.
                    .background(PullToClose(
                        moved: { offset.pull = $0 },
                        ended: { t, v in endPull(t, velocity: v, height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom) }))
                }
                .scrollPosition($scroll)
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, y in
                    offset.y = y
                    // The compact bar comes once the cover has scrolled away.
                    let s = y > w - 24
                    if s != scrolled { scrolled = s }
                    // The cover starts 12pt under the bar.
                    let u = y > 6
                    if u != artUnderBar { withAnimation(.easeOut(duration: 0.2)) { artUnderBar = u } }
                }
                if scrolled { compactHeader } else { topBar }
                // The flying cover is a Core Animation view, so the re-render the new track causes can't
                // delay or shorten it.
                CoverFlight(request: flight) { TrackTiming.mark("flight landed"); barHold = nil; flight = nil }
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .allowsHitTesting(false).accessibilityHidden(true).zIndex(4)
                if menuOpen {
                    MoreOptionsMenu(open: $menuOpen,
                                    onEqualizer: { withAnimation(Theme.ease) { eqOpen = true } })
                }
                if queueOpen {
                    QueueView(compact: $queueCompact) { withAnimation(Theme.ease) { queueOpen = false; queueCompact = false } }
                        .transition(.move(edge: .trailing)).zIndex(5)
                }
                if eqOpen {
                    EqualizerScreen { withAnimation(Theme.ease) { eqOpen = false } }
                        .transition(.move(edge: .trailing)).zIndex(6)
                }
                if let id = player.equalizer.announced, let curve = player.equalizer.curves[id], !eqOpen {
                    EqSwitchedBanner(curve: curve) {
                        player.equalizer.announced = nil
                        withAnimation(Theme.ease) { eqOpen = true }
                    }
                    .padding(.top, 4)
                    .frame(maxWidth: .infinity)
                    .transition(.move(edge: .top).combined(with: .opacity)).zIndex(7)
                    .task(id: id) {
                        try? await Task.sleep(for: .seconds(4))
                        withAnimation(Theme.ease) { if player.equalizer.announced == id { player.equalizer.announced = nil } }
                    }
                }
            }
            .coordinateSpace(.named("np"))
        }
        .modifier(PullOffset(scroll: offset))
        .sheet(isPresented: $playOnOpen) { PlayOnSheet() }
        // A failed transfer closes Play on, so its banner shows.
        .onChange(of: remote.transferFailures) { _, _ in playOnOpen = false }
        // The queue: a light status bar over its covers, and the theme's over the compact bar.
        .modifier(StatusBarScheme(scheme: queueOpen ? (queueCompact ? scheme : .dark) : menuOpen || (artUnderBar && !scrolled) ? .dark : nil))
        .onReceive(NotificationCenter.default.publisher(for: AVAudioSession.routeChangeNotification).receive(on: RunLoop.main)) { _ in
            elsewhere = PlayOn.elsewhere()
        }
    }

    // MARK: Art and bars

    /// The cover, 24pt in from each edge (radius 14, a soft shadow). Paused, it shrinks to 94%.
    /// Swiped sideways, the covers of the tracks before and after it come in from the sides (`CoverSwipe`).
    private func art(_ w: CGFloat) -> some View {
        let item = player.showing
        let n = player.showingNeighbours
        let url = { (q: NowShowing?) in q.map { ImageStore.fullSize($0.artwork, api: app.api, offline: app.reachability.offline) } }
        return CoverSwipe(width: w, current: item.map { .init(id: $0.id, url: url($0) ?? nil) },
                          previous: n.previous.map { .init(id: $0.id, url: url($0) ?? nil) },
                          next: n.next.map { .init(id: $0.id, url: url($0) ?? nil) },
                          paused: player.paused, shadow: .black.opacity(light ? 0.18 : 0.4),
                          crossfade: reduceMotion ? 0.2 : 0.24,
                          goNext: { player.next() }, goPrevious: { player.previous(restart: false) })
            .accessibilityElement()
            .accessibilityLabel(item.map { "Cover of \($0.coverName)" } ?? "")
    }

    /// The top bar's height under the status bar.
    static let barHeight: CGFloat = 44

    /// Playing elsewhere: the Coral device playing; else the AirPlay speaker.
    private var playingOn: String? { remote.playingOn?.name ?? elsewhere }

    /// The bar above the art: Close on the left, what is playing in the middle (album, playlist, artist or radio),
    /// More options on the right. Plain glyphs in the page's text colour, as the album page's bar.
    private var topBar: some View {
        HStack(spacing: 0) {
            Button { app.nav.nowPlayingOpen = false } label: {
                Image(systemName: "chevron.down").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44)
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("Close player")
            Spacer()
            Button { withAnimation(.easeOut(duration: 0.2)) { menuOpen = true } } label: {
                Image(systemName: "ellipsis").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44)
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("More options")
            // The album page's bar under the sheet has a More options too.
            .accessibilityIdentifier("np-more")
        }
        // The title is an overlay, so it never widens the bar: centred on the screen, between the two buttons.
        // It opens the page the queue was started from.
        .overlay {
            let route = sourceRoute
            Button { if let route { openSource(route) } } label: {
                Text(player.playingFrom).font(.headline).lineLimit(1)
            }
            .buttonStyle(.plain)
            .padding(.horizontal, 48)
            .frame(maxWidth: .infinity)
            .accessibilityLabel("Playing from \(player.playingFrom)")
            .accessibilityHint(route == nil ? "" : "Opens it")
            .accessibilityHidden(player.playingFrom.isEmpty)
        }
        // Over the cover the bar reads as on album pages: the art scrim and light glyphs.
        .foregroundStyle(artUnderBar ? Theme.onArt : Theme.fg)
        .padding(.horizontal, 8)
        .frame(height: Self.barHeight)
        .background(alignment: .top) {
            ArtScrim().opacity(artUnderBar ? 1 : 0).ignoresSafeArea(edges: .top).allowsHitTesting(false)
        }
    }

    /// The pull let go: far (120pt) or fast enough, the player slides the rest of the way down and only then
    /// closes, with no second animation, so it is gone before it can be opened again. Else it springs back.
    private func endPull(_ t: CGFloat, velocity v: CGFloat, height: CGFloat) {
        guard t > 0 else { return }
        guard t > 120 || v > 800 else { return withAnimation(.spring(duration: 0.35)) { offset.pull = 0 } }
        // Into the mini player: the player's top goes down to the mini player's (above the tab bar, about 150pt up
        // from the bottom) and it fades out on the way, rather than sliding off the screen.
        withAnimation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.3)) { offset.pull = max(t, height - 150); offset.fade = 0 } completion: {
            var tr = Transaction()
            tr.disablesAnimations = true
            withTransaction(tr) { app.nav.nowPlayingOpen = false }
        }
    }

    /// The artist line under the title opens the artist: one credited artist goes straight there, several open a
    /// list of them with their roles, as Go to artist in the track menu.
    @ViewBuilder private func artistLink(_ label: some View, _ artists: [TrackArtist]) -> some View {
        if artists.count == 1, let a = artists.first {
            Button { goToArtist(a) } label: { label }.buttonStyle(.plain).accessibilityHint("Opens the artist")
        } else if artists.count > 1 {
            Menu {
                ForEach(artists, id: \.id) { a in Button { goToArtist(a) } label: { Text(a.name); Text(a.role.rawValue) } }
            } label: { label }
            .buttonStyle(.plain).accessibilityHint("Shows the artists")
        } else {
            label
        }
    }

    private func goToArtist(_ a: TrackArtist) { app.nav.nowPlayingOpen = false; app.nav.path.append(.artist(a.id, a.name)) }

    /// The page the queue was started from: the album, playlist, artist, Favourites or Tracks. A radio has no page:
    /// its track's album, as "Playing from" does.
    private var sourceRoute: Route? {
        if let mix = player.playingMix { return .mix(mix.trackId) }
        guard let c = player.context else { return nil }
        switch c.kind {
        case .album: return .album(c.id)
        case .playlist: return .userPlaylist(c.id)
        case .artist: return .artist(c.id, player.source)
        case .radio: return player.current.map { .album($0.track.album.id) }
        case .favourites: return .playlist
        case .tracks: return .tracks
        case .mixes: return .mixes
        case .group(let key): return .group(key, player.source)
        }
    }

    private func openSource(_ route: Route) {
        app.nav.nowPlayingOpen = false
        if app.nav.path.last != route { app.nav.path.append(route) }
    }

    /// Scrolled: frosted bar with the track, a flat pause button and a 3pt progress line.
    /// A More like this tap: play it now without queueing it. On the scrolled player its cover flies to the bar's
    /// art (450 ms, cubic-bezier(.32,.72,0,1)); unscrolled, or with Reduce Motion, things only crossfade.
    private func showMore() {
        let first = player.shownRecommendations.count
        player.showMoreRecommendations()
        let next = player.shownRecommendations
        if next.count > first { DispatchQueue.main.async { similarFocus = next[next.startIndex + first].id } }
    }

    private func playSimilar(_ t: Track, from rect: CGRect) {
        TrackTiming.mark("tap More like this: \(t.title) (\(t.id)); playing was \(player.current?.track.title ?? "nothing") (\(player.current?.track.id ?? "-"))", reset: true)
        anchor = rect == .zero ? nil : (t.id, rect.minY)
        DispatchQueue.main.asyncAfter(deadline: .now() + 1) { if anchor?.id == t.id { anchor = nil } }
        let url = app.api?.url(app.catalog.artwork(t.album.id)?.small)
        guard scrolled, !reduceMotion, rect != .zero, barArt != .zero else { return player.playRecommendation(t) }
        // An album without a cover flies its no-cover tile.
        let img = url.flatMap { ImageStore.shared.cached($0) } ?? NoCoverArt.image
        // The old cover stays in the bar until the copy lands on it (the copy's completion swaps it under it).
        barHold = app.api?.url(player.showing?.artwork?.small)
        lighting?.nextChange = MoreLikeThisTap.settle
        flight = CoverFlight.Request(image: img, from: rect, to: barArt)
        // This pass only starts the flight; the new track (and the re-render it costs) comes on the next one.
        TrackTiming.mark("flight set")
        DispatchQueue.main.async { TrackTiming.mark("playRecommendation"); player.playRecommendation(t) }
    }

    /// Keeps the tapped row where it was: if anything above it changes height, scroll by the same amount.
    private func keepAnchored(_ id: String, _ r: CGRect) {
        guard let a = anchor, a.id == id else { return }
        let d = r.minY - a.y
        if abs(d) > 0.5 { scroll.scrollTo(y: offset.y + d) }
    }

    private var compactHeader: some View {
        let item = player.showing
        // The cover is held until the copy lands; the title, artist and progress change when it
        // takes off: out over 120 ms (ease-in), in over 180 ms (ease-out) from 120 ms.
        let shown = Swap(item)
        return VStack(spacing: 0) {
            HStack(spacing: 8) {
                Button { app.nav.nowPlayingOpen = false } label: {
                    Image(systemName: "chevron.down").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44)
                }
                .buttonStyle(IconButtonStyle()).accessibilityLabel("Close player")
                Button { withAnimation(Theme.ease) { scroll.scrollTo(edge: .top) } } label: {
                    HStack(spacing: 10) {
                        // The old cover stays until the flying copy has landed on it; never a blank slot.
                        Cover(url: barHold ?? app.api?.url(item?.artwork?.small), radius: 8, crossfade: reduceMotion ? 0.2 : nil)
                            .frame(width: 40, height: 40)
                            .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("np")) } action: { barArt = $0 }
                        // The old title and artist go up 6pt and out (150 ms); the new come up from 6pt (220 ms, +120 ms).
                        SwapFade(value: shown, lift: 6) { v in
                            VStack(alignment: .leading, spacing: 0) {
                                Text(v.title).font(.subheadline.weight(.semibold)).lineLimit(1)
                                    .foregroundStyle(v.unknown ? accent.secondary : Theme.fg)
                                HStack(spacing: 6) {
                                    if v.maybe { MaybePill() }
                                    Text(v.line).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                                }
                            }
                        }
                        Spacer(minLength: 0)
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain).accessibilityLabel("Back to the top")
                Button { player.toggle() } label: {
                    Image(systemName: player.paused ? "play.fill" : "pause.fill").font(.system(size: 22))
                        .foregroundStyle(light ? Color.white : Theme.onCoral)
                        .frame(width: 44, height: 44).background(Circle().fill(accent.coral))
                }
                .buttonStyle(IconButtonStyle()).accessibilityLabel(player.paused ? "Play" : "Pause")
            }
            .padding(.leading, 6).padding(.trailing, 16)
            .padding(.vertical, 6).frame(minHeight: 56)
            ProgressLine(shownId: shown.id).padding(.horizontal, 16).padding(.top, 12).padding(.bottom, 21)
        }
        .foregroundStyle(Theme.fg)
        .background {
            Rectangle().fill(.ultraThinMaterial)
                .overlay(light ? Color(UIColor(hex: 0xE3E9EF)).opacity(0.55) : Color(UIColor(hex: 0x0F1318)).opacity(0.55))
                .overlay(alignment: .bottom) { (light ? Color(UIColor(hex: 0x111821)).opacity(0.14) : Color.white.opacity(0.14)).frame(height: 0.5) }
                .ignoresSafeArea(edges: .top)
        }
        .transition(.opacity)
    }

    // MARK: Panel

    @ViewBuilder private var panel: some View {
        let item = player.current
        let showing = player.showing
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top, spacing: 12) {
                // A track change: the old title and artist fade out (120 ms ease-in), then the new fade in
                // (180 ms ease-out, from 120 ms). Reduce Motion: a 200 ms crossfade.
                SwapFade(value: Swap(showing)) { v in
                    VStack(alignment: .leading, spacing: 2) {
                        // A title too long for the line scrolls (`Marquee`) or wraps: Settings › Appearance.
                        Group {
                            if app.settings.nowPlayingTitle == .wrap {
                                Text(v.heading).font(.title2.weight(.bold)).tracking(-0.4).lineLimit(2)
                                    .fixedSize(horizontal: false, vertical: true)
                            } else {
                                Marquee(text: v.heading) { Text($0).font(.title.weight(.bold)).tracking(-0.52) }
                            }
                        }
                        .foregroundStyle(v.headingUnknown ? accent.secondary : Theme.fg)
                        .accessibilityIdentifier("np-title")
                        HStack(spacing: 6) {
                            if v.maybe {
                                MaybePill(confirm: v.confirms.map { id in { withAnimation(Theme.ease) { if let mix = player.playingMix { app.tracklists.confirm(id, in: mix.trackId) } } } })
                            }
                            // The mix's name is at the top. "ID - ID" has no artist: the empty line keeps the controls still.
                            artistLink(Text(v.detail.isEmpty ? " " : v.detail).font(.callout).foregroundStyle(accent.secondary).lineLimit(1), showing?.artists ?? [])
                                .accessibilityHidden(v.detail.isEmpty)
                        }
                    }
                }
                Spacer(minLength: 0)
                if item != nil {
                    HStack(spacing: 0) {
                        // In a mix the heart is the tune's. A tune that isn't in the library: no heart, but its space stays.
                        let target = showing?.favourite
                        let fav = target.map { app.favourites.isOn($0) } ?? false
                        Button { if let target { app.favourites.set(.track, target.id, !fav) } } label: {
                            Image(systemName: fav ? "heart.fill" : "heart").font(.system(size: 22))
                                .foregroundStyle(fav ? accent.coral : Theme.fg).frame(width: 44, height: 44)
                        }
                        .buttonStyle(IconButtonStyle())
                        .accessibilityLabel(fav ? "Remove from favourites" : "Add to favourites")
                        .opacity(target == nil ? 0 : 1).disabled(target == nil).accessibilityHidden(target == nil)
                    }
                    .padding(.top, -6).padding(.trailing, -10)
                }
            }
            SeekBar().padding(.top, 14)
            controls.padding(.top, 6)
            // The queue on the left, Play on on the right.
            HStack {
                Button { withAnimation(Theme.ease) { queueOpen = true } } label: {
                    Image(systemName: "list.bullet").font(.system(size: 19, weight: .medium)).foregroundStyle(accent.secondary)
                        .frame(width: 44, height: 44)
                }
                .buttonStyle(IconButtonStyle()).accessibilityLabel("Queue")
                Spacer()
                playOnButton
            }
            .padding(.horizontal, -10).padding(.top, 14)
            if let e = player.error {
                // The loading error, with the room the user asked for: 24pt above, 28pt below.
                HStack(alignment: .top, spacing: 8) {
                    Image(systemName: "exclamationmark.circle").font(.system(size: 18)).padding(.top, 1)
                    Text(e).font(.subheadline).lineSpacing(2).frame(maxWidth: .infinity, alignment: .leading)
                }
                .foregroundStyle(Theme.fg)
                .padding(.top, 24)
                .accessibilityElement(children: .contain)
            }
            upNext.padding(.top, player.error == nil ? 36 : 28)
        }
        .padding(.horizontal, 24).padding(.top, 26).padding(.bottom, 40)
    }

    /// Play on: the devices glyph; while the music plays elsewhere, with the device's name in the accent. Opens the
    /// Play on sheet.
    private var playOnButton: some View {
        Button { playOnOpen = true } label: {
            HStack(spacing: 6) {
                DevicesGlyph().frame(width: 22, height: 22)
                if let playingOn { Text(playingOn).font(.footnote.weight(.semibold)).lineLimit(1) }
            }
            .foregroundStyle(playingOn != nil ? accent.litText : accent.secondary)
            // With a name the label is wider than 44pt: keep its text off the screen edge (the row is pulled out 10pt).
            .padding(.trailing, playingOn != nil ? 10 : 0)
            .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel(playingOn.map { "Playing on \($0). Change where music plays" } ?? "Play on")
    }

    private var controls: some View {
        @Bindable var player = player
        return HStack {
            Button { player.shuffle.toggle() } label: {
                Image(systemName: "shuffle").font(.system(size: 21, weight: .medium)).frame(width: 44, height: 44)
                    .foregroundStyle(player.shuffle ? accent.lit : Theme.fg)
                    .background(ModeCircle(on: player.shuffle))
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("Shuffle").accessibilityValue(player.shuffle ? "On" : "Off")
            Spacer()
            Button { player.previous() } label: {
                Image(systemName: "backward.end.fill").font(.system(size: 30)).frame(width: 48, height: 48)
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("Previous track")
            Spacer()
            // The loading ring sits behind the button without taking part in layout: as a sibling it grew the
            // row by 10pt for the frames it showed.
            ZStack {
                Button { player.toggle() } label: {
                    Image(systemName: player.paused ? "play.fill" : "pause.fill").font(.system(size: 24))
                        .foregroundStyle(light ? Color.white : Theme.onCoral)
                        .frame(width: 60, height: 60)
                        // The glow is centred on the circle, so the row doesn't look like it dips in the middle.
                        .background(Circle().fill(accent.coral).shadow(color: accent.coralGlow, radius: 10))
                }
                .buttonStyle(IconButtonStyle())
                .accessibilityLabel(player.paused ? "Play" : "Pause")
                .accessibilityIdentifier("np-play")
                .accessibilityValue(player.buffering && !player.paused ? "Loading" : "")
            }
            .background { if player.buffering && !player.paused { LoadingRing().allowsHitTesting(false) } }
            Spacer()
            Button { player.next() } label: {
                Image(systemName: "forward.end.fill").font(.system(size: 30)).frame(width: 48, height: 48)
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("Next track").accessibilityIdentifier("np-next")
            Spacer()
            Button { player.cycleRepeat() } label: {
                Image(systemName: "repeat").font(.system(size: 21, weight: .medium))
                    .foregroundStyle(player.repeatMode != .off ? accent.lit : Theme.fg)
                    .frame(width: 44, height: 44)
                    .background(ModeCircle(on: player.repeatMode != .off))
                    // Repeat this track is the repeat glyph with a 14pt accent "1" badge.
                    .overlay(alignment: .topTrailing) {
                        if player.repeatMode == .one {
                            Text("1").font(.system(size: 10, weight: .semibold))
                                .foregroundStyle(Color(UIColor { $0.userInterfaceStyle == .light ? .white : UIColor(hex: 0x10141A) }))
                                .frame(minWidth: 14, minHeight: 14).background(Capsule().fill(accent.lit))
                                .padding(.top, 6).padding(.trailing, 6)
                        }
                    }
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("Repeat").accessibilityValue(player.repeatMode.rawValue)
        }
        .padding(.horizontal, -10)
    }

    /// One continuous list under the controls: Up next (the tracks after the playing one), then More like this.
    /// The played tracks and the playing one are on the Queue page (See all).
    private var upNext: some View {
        // Autoplayed tracks aren't the user's queue: they show, highlighted, in More like this instead.
        let mine = player.queueRows
        let start = player.upNextStart ?? mine.count
        // Also on a compilation, where the tracks' artists differ (as the Queue page shows them).
        let multiAlbum = Set(mine.map(\.element.track.album.id)).count > 1 || Set(mine.map(\.element.track.artistLine)).count > 1
        let autoplaying = player.current?.auto == true
        // Nothing of the user's after the playing track, and More like this plays next (a More like this track
        // plays, or autoplay is on): no Up next at all.
        let fromSimilar = autoplaying || (player.autoplay && player.repeatMode == .off && !app.reachability.offline)
        // In a mix with nothing after it the tracklist comes first too.
        let showUpNext = !((fromSimilar || player.playingMix != nil) && start >= mine.count)
        return LazyVStack(alignment: .leading, spacing: 0) {
            if showUpNext { listHeader("Up next", seeAll: { withAnimation(Theme.ease) { queueOpen = true } }) }
            if player.context?.kind == .radio, let album = player.current?.track.album.id { playingFrom(album) }
            if player.isLastTrack, showUpNext {
                Text("This is the last track.")
                    .font(.subheadline).lineSpacing(2).foregroundStyle(accent.secondary).padding(.top, 12)
            }
            ForEach(Array(mine[start...].enumerated()), id: \.element.element.id) { n, e in
                let (i, q) = (e.offset, e.element)
                // The number is the track's place in the user's queue, never its album track number.
                QueueRow(number: start + n + 1, title: q.track.title,
                         subtitle: multiAlbum ? q.track.artistLine : nil, duration: Int(q.track.durationInSeconds),
                         playing: false, played: false) { player.jump(to: i) }
                    .accessibilityIdentifier("upnext-row")
                    .modifier(SwipeToRemove(enabled: true) { withAnimation(Theme.ease) { player.remove(atOffsets: [i]) } })
            }
            // In a mix its tracklist takes the place of More like this.
            if let mix = player.playingMix {
                MixTracklistSection(list: mix).padding(.top, showUpNext ? 16 : 0)
            } else if !app.reachability.offline {
                // Offline, More like this is hidden (it's the server's).
                HStack(alignment: .center) {
                    Text("More like this").font(.headline)
                    Spacer()
                    AutoplayButton()
                }
                .padding(.bottom, 6)
                .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
                .padding(.top, 16).id("similar")
                let similar = player.shownRecommendations
                if similar.isEmpty, player.recommendationsLoaded {
                    Text("Similar tracks appear here after Coral analyses this track.")
                        .font(.subheadline).lineSpacing(2).foregroundStyle(accent.secondary).padding(.top, 12)
                } else {
                    ForEach(similar) { t in
                        SimilarRow(track: t, playing: autoplaying && player.current?.track.id == t.id,
                                   moved: { r in keepAnchored(t.id, r) }) { playSimilar(t, from: $0) }
                            .accessibilityFocused($similarFocus, equals: t.id)
                    }
                    if player.canShowMore {
                        // The next 10 appear below without moving the list; VoiceOver goes to the first of them.
                        ShowMorePill(loading: !player.recommendationsLoaded) { showMore() }
                    }
                }
            }
        }
    }

    private func listHeader(_ title: String, _ detail: String? = nil, seeAll: (() -> Void)? = nil) -> some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title).font(.headline)
            Spacer()
            if let detail { Text(detail).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1) }
            if let seeAll {
                Button(action: seeAll) { Text("See all").font(.subheadline).foregroundStyle(accent.litText) }
                    .buttonStyle(.plain).accessibilityLabel("See all of the queue")
            }
        }
        .padding(.bottom, 6)
        .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
    }

    /// "Playing from <title> radio ›" under Up next while a radio plays. A radio has no page,
    /// so it opens the playing track's album, as Go to album does.
    private func playingFrom(_ album: String) -> some View {
        let text = "Playing from \(player.source)"
        return Button { app.nav.nowPlayingOpen = false; app.nav.path.append(.album(album)) } label: {
            HStack(spacing: 4) {
                Text(text).lineLimit(1)
                Image(systemName: "chevron.right").font(.caption2.weight(.semibold)).opacity(0.8)
            }
            .font(.footnote).foregroundStyle(accent.secondary)
            .frame(maxWidth: .infinity, minHeight: 44, alignment: .leading).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        // The row moves 6pt up into the header's bottom padding.
        .padding(.top, -6)
        .accessibilityLabel(text)
        .accessibilityHint("Opens the album")
    }

}
