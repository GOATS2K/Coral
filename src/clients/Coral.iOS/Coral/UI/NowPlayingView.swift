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
                Wash(glow: app.api?.url(player.current?.artwork?.medium), height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom,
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
        // Light: ink status bar over the light compact bar.
        .modifier(StatusBarScheme(scheme: queueOpen && queueCompact ? scheme : menuOpen || (artUnderBar && !scrolled) ? .dark : nil))
        .onReceive(NotificationCenter.default.publisher(for: AVAudioSession.routeChangeNotification).receive(on: RunLoop.main)) { _ in
            elsewhere = PlayOn.elsewhere()
        }
        #if DEBUG
        .task {
            guard RatingDesign.scrollsToSimilar else { return }
            try? await Task.sleep(for: .seconds(2))
            scroll.scrollTo(id: "similar", anchor: .top)
        }
        #endif
    }

    // MARK: Art and bars

    /// The cover, 24pt in from each edge (radius 14, a soft shadow). Paused, it shrinks to 94%.
    /// Swiped sideways, the covers of the tracks before and after it come in from the sides (`CoverSwipe`).
    private func art(_ w: CGFloat) -> some View {
        let item = player.current
        let n = player.neighbours
        let url = { (q: QueueItem?) in q.map { ImageStore.fullSize($0.artwork, api: app.api, offline: app.offline) } }
        return CoverSwipe(width: w, current: item.map { .init(id: $0.id, url: url($0) ?? nil) },
                          previous: n.previous.map { .init(id: $0.id, url: url($0) ?? nil) },
                          next: n.next.map { .init(id: $0.id, url: url($0) ?? nil) },
                          paused: player.paused, shadow: .black.opacity(light ? 0.18 : 0.4),
                          crossfade: reduceMotion ? 0.2 : 0.24,
                          goNext: { player.next() }, goPrevious: { player.previous(restart: false) })
            .accessibilityElement()
            .accessibilityLabel(item.map { "Cover of \($0.track.album.name)" } ?? "")
    }

    /// The top bar's height under the status bar.
    static let barHeight: CGFloat = 44

    /// Playing elsewhere: the Coral device playing; else the AirPlay speaker.
    private var playingOn: String? { remote.playingOn?.name ?? elsewhere }

    /// The bar above the art: Close on the left, what is playing in the middle (album, playlist, artist or radio),
    /// More options on the right. Plain glyphs in the page's text colour, as the album page's bar.
    private var topBar: some View {
        HStack(spacing: 0) {
            Button { app.nowPlayingOpen = false } label: {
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
                Text(player.source).font(.headline).lineLimit(1)
            }
            .buttonStyle(.plain)
            .padding(.horizontal, 48)
            .frame(maxWidth: .infinity)
            .accessibilityLabel("Playing from \(player.source)")
            .accessibilityHint(route == nil ? "" : "Opens it")
            .accessibilityHidden(player.source.isEmpty)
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
            withTransaction(tr) { app.nowPlayingOpen = false }
        }
    }

    /// The artist line under the title opens the artist: one credited artist goes straight there, several open a
    /// list of them with their roles, as Go to artist in the track menu.
    @ViewBuilder private func artistLink(_ label: some View, _ track: Track?) -> some View {
        let artists = track?.creditedArtists ?? []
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

    private func goToArtist(_ a: TrackArtist) { app.nowPlayingOpen = false; app.path.append(.artist(a.id, a.name)) }

    /// The page the queue was started from: the album, playlist, artist, Favourites or Tracks. A radio has no page:
    /// its track's album, as "Playing from" does.
    private var sourceRoute: Route? {
        guard let c = player.context else { return nil }
        switch c.kind {
        case .album: return .album(c.id)
        case .playlist: return .userPlaylist(c.id)
        case .artist: return .artist(c.id, player.source)
        case .radio: return player.current.map { .album($0.track.album.id) }
        case .favourites: return .playlist
        case .tracks: return .tracks
        }
    }

    private func openSource(_ route: Route) {
        app.nowPlayingOpen = false
        if app.path.last != route { app.path.append(route) }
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
        let url = app.api?.url(app.artwork(t.album.id)?.small)
        guard scrolled, !reduceMotion, rect != .zero, barArt != .zero else { return player.playRecommendation(t) }
        // An album without a cover flies its no-cover tile.
        let img = url.flatMap { ImageStore.shared.cached($0) } ?? NoCoverArt.image
        // The old cover stays in the bar until the copy lands on it (the copy's completion swaps it under it).
        barHold = app.api?.url(player.current?.artwork?.small)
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
        let item = player.current
        // The cover is held until the copy lands; the title, artist and progress change when it
        // takes off: out over 120 ms (ease-in), in over 180 ms (ease-out) from 120 ms.
        let shown: (id: UUID?, title: String, artist: String) = (item?.id, item?.track.title ?? "", item?.track.artistLine ?? "")
        return VStack(spacing: 0) {
            HStack(spacing: 8) {
                Button { app.nowPlayingOpen = false } label: {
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
                        SwapFade(value: Swap(id: shown.id, title: shown.title, artist: shown.artist), lift: 6) { v in
                            VStack(alignment: .leading, spacing: 0) {
                                Text(v.title).font(.subheadline.weight(.semibold)).lineLimit(1)
                                Text(v.artist).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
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
        VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top, spacing: 12) {
                // A track change: the old title and artist fade out (120 ms ease-in), then the new fade in
                // (180 ms ease-out, from 120 ms). Reduce Motion: a 200 ms crossfade.
                SwapFade(value: Swap(id: item?.id, title: item?.track.title ?? "", artist: item?.track.artistLine ?? "")) { v in
                    VStack(alignment: .leading, spacing: 2) {
                        // A title too long for the line scrolls (`Marquee`) or wraps: Settings › Appearance.
                        Group {
                            if app.nowPlayingTitle == .wrap {
                                Text(v.title).font(.title2.weight(.bold)).tracking(-0.4).lineLimit(2)
                                    .fixedSize(horizontal: false, vertical: true)
                            } else {
                                Marquee(text: v.title) { Text($0).font(.title.weight(.bold)).tracking(-0.52) }
                            }
                        }
                        .accessibilityIdentifier("np-title")
                        artistLink(Text(v.artist).font(.callout).foregroundStyle(accent.secondary).lineLimit(1), item?.track)
                    }
                }
                Spacer(minLength: 0)
                if let t = item?.track {
                    HStack(spacing: 0) {
                        // Dislike and Like, touching, before the heart (task 324).
                        if let ctx = RateContext.playing(item, context: player.context) { RateButtons(track: t, context: ctx) }
                        let fav = app.favourites.track(t)
                        Button { toggleFavourite(t, fav) } label: {
                            Image(systemName: fav ? "heart.fill" : "heart").font(.system(size: 22))
                                .foregroundStyle(fav ? accent.coral : Theme.fg).frame(width: 44, height: 44)
                        }
                        .buttonStyle(IconButtonStyle())
                        .accessibilityLabel(fav ? "Remove from favourites" : "Add to favourites")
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
        let fromSimilar = autoplaying || (player.autoplay && player.repeatMode == .off && !app.offline)
        let showUpNext = !(fromSimilar && start >= mine.count)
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
            // Offline, More like this is hidden (it's the server's).
            if !app.offline {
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
        return Button { app.nowPlayingOpen = false; app.path.append(.album(album)) } label: {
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

    private func toggleFavourite(_ t: Track, _ fav: Bool) { app.favourites.set(.track, t.id, !fav) }

}

/// Swipe the cover sideways to change track. The covers sit in a row a screen width apart: the playing one, and the
/// tracks before and after it off-screen on either side. The row follows the finger; let go far (60pt) or fast
/// enough and the neighbour slides into place and plays, else the row springs back. With no track that way it only
/// gives a little. Right to left is the next track, left to right the one before. A drag that starts mostly downward
/// is left to the pull to close. Each cover is keyed by its queue item, so the one that slid in stays put as it
/// becomes the playing one. The offset lives here, so a drag frame redraws only the covers.
struct CoverSwipe: View {
    struct Slot: Equatable { let id: UUID; let url: URL? }
    let width: CGFloat
    let current: Slot?
    let previous: Slot?
    let next: Slot?
    let paused: Bool
    let shadow: Color
    let crossfade: Double
    let goNext: () -> Void
    let goPrevious: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private struct Drag { var dx: CGFloat = 0; var sideways: Bool? }
    /// Resets on its own when the drag ends or iOS cancels it (the scroll view took the touch).
    @GestureState private var drag = Drag()
    /// Where the row rests after a release: springing back, or sliding the neighbour in.
    @State private var slide: CGFloat = 0

    private var side: CGFloat { width - 48 }
    /// The row is moving (a drag or its release): no fade on a track change then.
    private var moving: Bool { drag.dx != 0 || slide != 0 }

    var body: some View {
        let shift = slide + give(drag.dx)
        ZStack {
            ForEach(slots(shift), id: \.slot.id) { place, slot in
                Cover(url: slot.url, radius: 14, crossfade: place == 0 ? crossfade : nil)
                    .frame(width: side, height: side)
                    .scaleEffect(place == 0 && paused ? 0.94 : 1)
                    .animation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.6), value: paused)
                    .shadow(color: shadow, radius: 26, y: 14)
                    .offset(x: CGFloat(place) * width + shift)
                    .transition(.opacity)
            }
        }
        .frame(width: width, height: side)
        // A track change from elsewhere (a button, the lock screen): the new cover fades in over the old one.
        .animation(moving ? nil : .easeOut(duration: crossfade), value: current?.id)
        .contentShape(Rectangle())
        .simultaneousGesture(DragGesture(minimumDistance: 12)
            .updating($drag) { v, d, _ in
                if d.sideways == nil { d.sideways = abs(v.translation.width) > abs(v.translation.height) }
                d.dx = d.sideways == true ? v.translation.width : 0
            }
            .onEnded { v in
                let dx = v.translation.width
                guard abs(dx) > abs(v.translation.height) else { return }
                // Picks up where the finger let go: the drag resets to 0 in the same update.
                slide = give(dx)
                let target = dx < 0 ? next : previous
                guard target != nil, abs(dx) > 60 || abs(v.predictedEndTranslation.width) > 160 else {
                    return withAnimation(.spring(duration: 0.3)) { slide = 0 }
                }
                let go = dx < 0 ? goNext : goPrevious
                if reduceMotion { slide = 0; return go() }
                withAnimation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.3)) { slide = dx < 0 ? -width : width } completion: {
                    // The neighbour is now in the middle: it becomes the playing cover where it is.
                    var t = Transaction()
                    t.disablesAnimations = true
                    withTransaction(t) { go(); slide = 0 }
                }
            })
    }

    /// The covers to draw with their place in the row (-1, 0, 1): the playing one, and the neighbour on the side the
    /// row is moving towards (with two tracks on Repeat All both neighbours are the same item).
    private func slots(_ shift: CGFloat) -> [(place: Int, slot: Slot)] {
        var r: [(Int, Slot)] = []
        if let current { r.append((0, current)) }
        if shift > 0, let previous, previous.id != current?.id { r.append((-1, previous)) }
        if shift < 0, let next, next.id != current?.id { r.append((1, next)) }
        return r
    }

    /// Past the last track (or before the first) the row only gives a little.
    private func give(_ dx: CGFloat) -> CGFloat {
        if dx < 0, next == nil { return dx * 0.25 }
        if dx > 0, previous == nil { return dx * 0.25 }
        return dx
    }
}

/// One line of text that scrolls when it doesn't fit: after 2.5 s it moves left at 30pt/s until a second copy, 40pt
/// behind, has taken its place, then waits again. The right edge fades over 12pt while it can scroll, the left one
/// only while it moves. The scroll is one
/// linear animation per round, so Core Animation moves it; the loop is the view's task and ends with the view.
/// Reduce Motion: no scroll, the line ends in "…".
struct Marquee<Label: View>: View {
    let text: String
    @ViewBuilder let label: (String) -> Label
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    /// Off screen (Coral in the background) it stops: nobody sees it.
    @Environment(\.scenePhase) private var phase
    @State private var textWidth: CGFloat = 0
    @State private var boxWidth: CGFloat = 0
    @State private var shift: CGFloat = 0

    private static var gap: CGFloat { 40 }
    private var scrolls: Bool { !reduceMotion && textWidth > boxWidth + 1 && boxWidth > 0 }

    var body: some View {
        // The box takes the line's height and the width it is given; the text is measured at its full width.
        label(text).lineLimit(1).hidden()
            .frame(maxWidth: .infinity, alignment: .leading)
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { boxWidth = $0 }
            .overlay(alignment: .leading) {
                if scrolls {
                    HStack(spacing: Self.gap) { label(text).fixedSize(); label(text).fixedSize() }
                        .offset(x: shift)
                        .frame(width: boxWidth, alignment: .leading)
                        .clipped()
                        // The left edge fades only while the line moves: at rest the title starts sharp.
                        .mask(LinearGradient(stops: [.init(color: shift < 0 ? .clear : .black, location: 0),
                                                     .init(color: .black, location: 12 / max(boxWidth, 1)),
                                                     .init(color: .black, location: 1 - 12 / max(boxWidth, 1)), .init(color: .clear, location: 1)],
                                             startPoint: .leading, endPoint: .trailing))
                } else {
                    label(text).lineLimit(1)
                }
            }
            .background(alignment: .leading) {
                label(text).fixedSize().hidden()
                    .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { textWidth = $0 }
            }
            .accessibilityElement().accessibilityLabel(text)
            .task(id: "\(text)|\(scrolls)|\(phase == .active)") {
                shift = 0
                guard scrolls, phase == .active else { return }
                let distance = textWidth + Self.gap
                while !Task.isCancelled {
                    try? await Task.sleep(for: .seconds(2.5))
                    guard !Task.isCancelled else { return }
                    withAnimation(.linear(duration: distance / 30)) { shift = -distance }
                    try? await Task.sleep(for: .seconds(distance / 30))
                    guard !Task.isCancelled else { return }
                    // The second copy now sits where the first began: jump back without a frame's difference.
                    var t = Transaction(); t.disablesAnimations = true
                    withTransaction(t) { shift = 0 }
                }
            }
    }
}

/// The 44pt control in a dark frosted circle, readable over any cover (.55 fill for 3:1 contrast over white).
struct OverArtIcon: View {
    let symbol: String
    var body: some View {
        Image(systemName: symbol).font(.system(size: 19, weight: .medium))
            .foregroundStyle(Theme.onArt)
            .frame(width: 44, height: 44)
            .background(Circle().fill(.ultraThinMaterial).overlay(Circle().fill(Color(red: 10 / 255, green: 12 / 255, blue: 16 / 255).opacity(0.55))))
            .environment(\.colorScheme, .dark)
    }
}

/// The panel's glass: a light blur with a faint tint, no edge or sheen (rgba(15,19,24,.14) dark,
/// rgba(255,255,255,.22) light).
struct PanelGlass: View {
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        Rectangle().fill(.ultraThinMaterial)
            .overlay(scheme == .light ? Color.white.opacity(0.22) : Color(UIColor(hex: 0x0F1318)).opacity(0.14))
    }
}

enum MoreLikeThisTap {
    /// The wash, blur and accent settle over 600 ms, cubic-bezier(.2,.8,.2,1).
    static let settle = Animation.timingCurve(0.2, 0.8, 0.2, 1, duration: 0.6)
}

/// Ease-in-out (smoothstep) of x, clamped to 0…1.
enum Fade {
    static func curve(_ x: Double) -> Double { let x = min(1, max(0, x)); return x * x * (3 - 2 * x) }
}

/// The title and artist a SwapFade shows.
struct Swap: Equatable { let id: UUID?; let title: String; let artist: String }

/// The cover's Wash behind everything: its colour running down into the ground, the blurred cover laid over it
/// at overlay blend, and the dot grid at .35.
struct Wash: View {
    let glow: URL?
    let height: CGFloat
    /// Where the upside-down blurred cover sits, in points: below the art on Now playing and the album
    /// sleeve (330), behind the large title on the artist page (-200).
    var glowY: CGFloat = 330
    /// The library pages' Wash (CoverColors.washStops `page`).
    var page = false
    /// A More like this tap's 600 ms settle, while a scrolled tap's copy is in the air.
    var settle: Animation? = nil
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let colors = accent.colors
        let stops = accent.washStops(light: scheme == .light, page: page)
        GeometryReader { g in
            let k = g.size.width / 390
            ZStack(alignment: .topLeading) {
                LinearGradient(stops: stops, startPoint: .top, endPoint: .bottom)
                BlurredCover(url: glow, brightness: colors.glowBrightness)
                    .frame(width: 550 * k, height: 600 * k)
                    .rotationEffect(.degrees(180))
                    .blendMode(.overlay)
                    .opacity(0.5)
                    .offset(x: -80 * k, y: glowY * k)
                DotGrid().opacity(0.35)
            }
        }
        // A track change: Now playing's wash and blur settle over 400 ms (ease-in-out); the library pages keep 600 ms.
        .animation(settle ?? .easeInOut(duration: page ? 0.6 : (reduceMotion ? 0.2 : 0.4)), value: colors)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// Queue row: 13pt number column, single-line 16pt title, 13pt duration; 58pt with an artist line.
private struct QueueRow: View {
    @Environment(Accent.self) private var accent
    @Environment(Player.self) private var player
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    let number: Int
    let title: String
    let subtitle: String?
    let duration: Int
    let playing: Bool
    let played: Bool
    let action: () -> Void

    /// 0 upcoming, 1 played, 2 playing.
    private var state: Int { playing ? 2 : played ? 1 : 0 }
    /// The states the fade shows, set together when the state changes; `shown` nil until the first change.
    @State private var old: Int?
    @State private var shown: Int?
    @State private var changedAt = Date.distantPast
    @State private var fading = false

    var body: some View {
        Button(action: action) {
            // When a row's state changes, the old state fades out over 0–180 ms while the new fades
            // in over 60–240 ms, both ease-in-out, so Up next never goes blank. Reduce Motion: 200 ms crossfade.
            // Computed from the time of the change, so a row that was offscreen (More like this taps
            // happen scrolled down) draws its resting state instead of a fade frozen at its start.
            TimelineView(.animation(paused: !fading)) { ctx in
                let t = ctx.date.timeIntervalSince(changedAt)
                let o = reduceMotion ? Fade.curve(1 - t / 0.2) : 1 - Fade.curve(t / 0.18)
                let n = reduceMotion ? Fade.curve(t / 0.2) : Fade.curve((t - 0.06) / 0.18)
                ZStack {
                    if let old, o > 0 { content(old).opacity(o).accessibilityHidden(true) }
                    content(shown ?? state).opacity(n)
                }
            }
            .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
        }
        .onChange(of: state) { prev, new in
            old = prev; shown = new; changedAt = Date(); fading = true
            Task { try? await Task.sleep(for: .milliseconds(300)); if Date().timeIntervalSince(changedAt) >= 0.3 { fading = false; old = nil } }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(title)\(subtitle.map { ", \($0)" } ?? "")")
        .accessibilityAddTraits(playing ? .isSelected : [])
    }

    private func content(_ state: Int) -> some View {
        HStack(spacing: 14) {
            Group {
                if state == 2 { EqBars(paused: player.paused) } else { Text("\(number)").font(.footnote).foregroundStyle(accent.secondary) }
            }
            .frame(width: 20, alignment: .trailing)
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.callout.weight(state == 2 ? .semibold : .regular)).lineLimit(1)
                if let subtitle { Text(subtitle).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1) }
            }
            Spacer(minLength: 0)
            Text(fmt(Double(duration))).font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
        }
        .foregroundStyle(state == 2 ? accent.litText : state == 1 ? accent.secondary : Theme.fg)
        .padding(.vertical, 6).frame(minHeight: subtitle == nil ? 46 : 58)
    }
}

/// More like this row: 64pt, 48pt art, 17pt title, 15pt "artist · album", inset hairline.
/// The ∞ Autoplay switch beside More like this. Lit when on; dimmed and disabled while repeat is on.
struct AutoplayButton: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent

    var body: some View {
        let on = player.autoplay && player.repeatMode == .off
        Button { player.autoplay.toggle() } label: {
            Image(systemName: "infinity").font(.system(size: 17, weight: .semibold))
                // The cover's accent on the same tinted circle as active shuffle and repeat, not a fixed coral.
                .foregroundStyle(on ? accent.lit : accent.secondary)
                .frame(width: 36, height: 36)
                .background(ModeCircle(on: on, size: 36))
                .frame(width: 44, height: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        // The 36pt circle's edge sits on the 16pt margin (its 44pt hit area overhangs by 4).
        .padding(.trailing, -4).padding(.vertical, -4)
        .disabled(player.repeatMode != .off)
        .opacity(player.repeatMode != .off ? 0.35 : 1)
        .accessibilityLabel("Autoplay")
        .accessibilityValue(player.autoplay ? "On" : "Off")
        .accessibilityAddTraits(player.autoplay ? .isSelected : [])
    }
}

private struct SimilarRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let track: Track
    var playing = false
    /// Reports where the row's cover is, so the player can keep a tapped row still.
    var moved: (CGRect) -> Void = { _ in }
    /// Gets the cover's frame in the player, for a More like this tap's flight.
    let action: (CGRect) -> Void
    @Environment(Player.self) private var player
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var coverRect: CGRect = .zero
    /// The bars and accent title fade in over 200 ms, cubic-bezier(.2,.8,.2,1), once the copy has landed.
    private var fadeIn: Animation { reduceMotion ? .easeOut(duration: 0.2) : .timingCurve(0.2, 0.8, 0.2, 1, duration: 0.2).delay(0.45) }
    /// The row that was playing lets go at once, with a 120 ms fade-out (it used the 450 ms delay too).
    private var fadeOut: Animation { reduceMotion ? .easeInOut(duration: 0.2) : .easeIn(duration: 0.12) }

    var body: some View {
        HStack(spacing: 4) {
        Button { action(coverRect) } label: {
            HStack(spacing: 12) {
                // Tracks from the API carry no album artwork (SimpleTrackAlbumDto); take it from the library, like QueueRow.
                Cover(url: app.api?.url(app.artwork(track.album.id)?.small), radius: 8).frame(width: 48, height: 48)
                    .onGeometryChange(for: CGRect.self) { $0.frame(in: .named("np")) } action: { coverRect = $0; moved($0) }
                    .overlay {
                        // The bars fade in over 200 ms once the flying cover has landed.
                        if playing { ArtPlayingBars(radius: 8).transition(.asymmetric(insertion: .opacity.animation(fadeIn), removal: .opacity.animation(fadeOut))) }
                    }
                VStack(alignment: .leading, spacing: 0) {
                    // The autoplayed track that's playing, in the accent like the other lists.
                    Text(track.title).font(.body.weight(playing ? .semibold : .regular)).lineLimit(1)
                        .foregroundStyle(playing ? accent.playingText : Theme.fg)
                        // Only the colour and weight animate; the row's layout never does.
                        .animation(playing ? fadeIn : fadeOut, value: playing)
                    // The artist only.
                    Text(track.artistLine).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1)
                }
                .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .leading)
            }
            .padding(.vertical, 6).frame(minHeight: 64)
        }
        .buttonStyle(RowStyle())
        .accessibilityAddTraits(playing ? .isSelected : [])
        // "<title>, <artist>, Playing", like the playing Up next row.
        .accessibilityLabel("\(track.title), \(track.artistLine)\(playing ? ", Playing" : "")\(RatedMark.spoken(app.ratings.rating(track.id, player.rateContext(forRecommendation: track))))")
        .accessibilityIdentifier("similar-row")
            RatedMark(trackId: track.id, context: player.rateContext(forRecommendation: track))
            // The track menu on a recommendation: Play next and Add to queue move it into the queue.
            Menu {
                TrackMenuItems(track: track, rate: player.rateContext(forRecommendation: track))
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(playing ? accent.playingDots : accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, -10)
            .accessibilityLabel("More options for \(track.title)")
        }
        // The hairline runs under the text and the ···, from the art's edge.
        .overlay(alignment: .bottom) { Theme.edge.opacity(1.6).frame(height: 0.5).padding(.leading, 60) }
    }
}

/// A 2pt ring that spins around the play button while a track loads.
private struct LoadingRing: View {
    @Environment(Accent.self) private var accent
    @State private var spin = false
    var body: some View {
        ZStack {
            Circle().stroke(Theme.track, lineWidth: 2)
            Circle().trim(from: 0, to: 0.25).stroke(accent.coral, style: StrokeStyle(lineWidth: 2, lineCap: .round))
                .rotationEffect(.degrees(spin ? 360 : 0))
        }
        .frame(width: 68, height: 68)
        .onAppear { withAnimation(.linear(duration: 1).repeatForever(autoreverses: false)) { spin = true } }
        .accessibilityHidden(true)
    }
}

/// 3pt progress line under the compact header.
private struct ProgressLine: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    var shownId: UUID? = nil
    var body: some View {
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(Theme.track)
                Capsule().fill(accent.coral).frame(width: g.size.width * CGFloat(min(1, player.position / max(player.duration, 1))))
                    // A new track sends it back to 0 in 200 ms, cubic-bezier(.2,.8,.2,1).
                    .animation(.timingCurve(0.2, 0.8, 0.2, 1, duration: 0.2), value: shownId)
            }
        }
        .frame(height: 3)
        .accessibilityElement()
        .accessibilityLabel("Progress")
        .accessibilityValue("\(fmt(player.position)) of \(fmt(player.duration))")
    }
}

/// What More options opens: the track menu anchored under the button, over a dimmed blur.
private struct MoreOptionsMenu: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Binding var open: Bool
    let onEqualizer: () -> Void

    var body: some View {
        let item = player.current
        ZStack(alignment: .topTrailing) {
            Rectangle().fill(.ultraThinMaterial).overlay(Color(red: 6 / 255, green: 8 / 255, blue: 11 / 255).opacity(0.42))
                .environment(\.colorScheme, .dark)
                .ignoresSafeArea()
                .onTapGesture { close() }
                .accessibilityLabel("Close options")
                .accessibilityAddTraits(.isButton)
            VStack(alignment: .trailing, spacing: 8) {
                // Where the bar's ··· sits (8pt from the edge), over the scrim.
                Button { close() } label: {
                    Image(systemName: "ellipsis").font(.system(size: 19, weight: .medium)).foregroundStyle(Theme.onArt)
                        .frame(width: 44, height: 44)
                }
                .buttonStyle(IconButtonStyle()).accessibilityLabel("Close options")
                .padding(.trailing, -8)
                if let t = item?.track {
                    VStack(spacing: 0) {
                        // The same items, order and glyphs as the track menu, less what Now playing has elsewhere
                        // (Play next; the heart is in the title row).
                        row("text.line.last.and.arrowtriangle.forward", "Add to queue") {
                            close()
                            let id = player.enqueue(t)
                            app.queueNotice = QueueNotice(artwork: app.artwork(t.album.id), text: "Added to queue", undo: id)
                        }
                        Theme.line.frame(height: 1)
                        row("dot.radiowaves.left.and.right", "Start radio") { close(); app.startRadio(t, player: player) }
                        Theme.line.frame(height: 1)
                        // The Add to playlist sheet for the playing track.
                        row("text.badge.plus", "Add to playlist") { close(); app.addToPlaylist = t }
                        Theme.line.frame(height: 1)
                        // Downloaded: this track only, as the track menu.
                        if app.downloads.local(t.id) == nil {
                            row(Image(systemName: "arrow.down.to.line"), "Download") {
                                close()
                                if app.explainOfflineDownload() { return }
                                if let q = app.downloadQuality.query {
                                    app.downloads.download(track: t, artwork: app.artwork(t.album.id), quality: q)
                                } else { app.downloadTrack = t }
                            }
                            .opacity(app.offline ? 0.4 : 1)
                            .accessibilityValue(app.offline ? "Unavailable offline" : "")
                        } else {
                            row(Image("download-slash"), "Remove download") { close(); app.downloads.removeTrack(t.id) }
                        }
                        groupGap
                        row("pianokeys", "Track details") { close(); app.trackDetails = t }
                        groupGap
                        // The album glyph: the Albums tab's icon, as in the track menu.
                        row(Image("menu-albums"), "Go to album", detail: t.album.name) {
                            close(); app.nowPlayingOpen = false; app.path.append(Route.album(t.album.id))
                        }
                        groupGap
                        // Names the output and its curve.
                        row("slider.horizontal.3", "Equalizer", detail: player.equalizer.currentCurve.map { "\($0.name) · \($0.summary)" }) {
                            close(); onEqualizer()
                        }
                        // Never Various Artists; with nobody else credited the menu ends at Equalizer.
                        let credited = t.creditedArtists
                        if !credited.isEmpty {
                            groupGap
                            Text("Artists").font(.footnote).foregroundStyle(accent.secondary)
                                .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 16).padding(.top, 10).padding(.bottom, 2)
                            ForEach(credited) { a in
                                row("person", a.name, detail: a.role.rawValue) {
                                    close(); app.nowPlayingOpen = false; app.path.append(Route.artist(a.id, a.name))
                                }
                            }
                        }
                    }
                    .frame(width: 300)
                    .background {
                        RoundedRectangle(cornerRadius: 16, style: .continuous).fill(.ultraThinMaterial)
                            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(Color(UIColor(hex: 0x1E242C)).opacity(0.72)))
                            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(Color.white.opacity(0.08)))
                            .shadow(color: .black.opacity(0.45), radius: 30, y: 24)
                    }
                    .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
                    .accessibilityElement(children: .contain)
                    .accessibilityLabel("Track options")
                }
            }
            .padding(.trailing, 16)
            .foregroundStyle(Color(UIColor(hex: 0xEEF2F6)))
            .environment(\.colorScheme, .dark)
        }
        .transition(.opacity)
    }

    private var groupGap: some View { Color.black.opacity(0.22).frame(height: 8) }

    private func row(_ symbol: String, _ label: String, detail: String? = nil, action: @escaping () -> Void) -> some View {
        row(Image(systemName: symbol), label, detail: detail, action: action)
    }

    private func row(_ icon: Image, _ label: String, detail: String? = nil, action: @escaping () -> Void) -> some View {
        Button(action: action) {
            HStack(spacing: 12) {
                icon.font(.system(size: 17)).frame(width: 20)
                Text(label).font(.callout).lineLimit(1).layoutPriority(1)
                Spacer(minLength: 8)
                if let detail { Text(detail).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1).frame(maxWidth: 180, alignment: .trailing) }
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 6).frame(minHeight: 46)
            .contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
    }

    private func close() { withAnimation(.easeOut(duration: 0.2)) { open = false } }

}

/// Thick rounded track inside the panel margins with the times under its ends (after Oto).
struct SeekBar: View {
    @Environment(Player.self) private var player
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var scrub: Double?

    var body: some View {
        let d = max(player.duration, 1)
        let t = scrub ?? player.position
        VStack(spacing: 4) {
            GeometryReader { g in
                let p = CGFloat(min(1, max(0, t / d)))
                ZStack(alignment: .leading) {
                    Capsule().fill(Theme.track).frame(height: 6)
                    // A glow sweeps the track, under the fill, while loading or retrying.
                    if player.buffering || (player.error != nil && !player.canSkipError) {
                        BufferSweep(color: accent.coral.opacity(0.45)).frame(height: 6).clipShape(Capsule())
                    }
                    Capsule().fill(accent.coral).frame(width: max(6, g.size.width * p), height: 6)
                    Circle().fill(accent.coral).frame(width: 16, height: 16)
                        .shadow(color: .black.opacity(0.25), radius: 3, y: 2)
                        .scaleEffect(scrub != nil ? 1.4 : 1)
                        .offset(x: g.size.width * p - 8)
                }
                .frame(maxHeight: .infinity)
                .contentShape(Rectangle())
                .gesture(DragGesture(minimumDistance: 0)
                    .onChanged { v in scrub = Double(min(1, max(0, v.location.x / g.size.width))) * d }
                    .onEnded { _ in if let s = scrub { player.seek(to: s) }; scrub = nil })
                .animation(.spring(response: 0.2), value: scrub != nil)
            }
            .frame(height: 22)
            HStack {
                Text(fmt(t))
                Spacer()
                // Remaining or the track's length: Settings › Appearance.
                Text(app.nowPlayingTime == .total ? fmt(d) : "-" + fmt(max(0, d - t)))
            }
            .font(.footnote).monospacedDigit().opacity(0.8)
        }
        .accessibilityElement()
        .accessibilityLabel("Seek")
        .accessibilityValue("\(fmt(t)) of \(fmt(d))")
        .accessibilityAdjustableAction { dir in
            player.seek(to: max(0, min(d, player.position + (dir == .increment ? 15 : -15))))
        }
    }
}

/// The web player's buffering shimmer (player-progress.tsx): a bar a quarter of the track wide sweeps left to right
/// over 1.2s, ease-in-out, repeating. With Reduce Motion on it's a still fill at half the opacity.
struct BufferSweep: View {
    let color: Color
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @State private var swept = false
    var body: some View {
        GeometryReader { g in
            if reduceMotion {
                color.opacity(0.5)
            } else {
                color.frame(width: g.size.width / 4)
                    .offset(x: swept ? g.size.width : -g.size.width / 4)
                    .onAppear { withAnimation(.easeInOut(duration: 1.2).repeatForever(autoreverses: false)) { swept = true } }
            }
        }
        .clipped()
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

@Observable final class SheetScroll {
    var y: CGFloat = 0
    /// Now playing pulled down from the top: how far the whole player follows the finger.
    var pull: CGFloat = 0
    /// Fades the player out as a pull closes it into the mini player.
    var fade: Double = 1
}

/// Moves Now playing down by the pull, reading it in a modifier of its own so a drag frame doesn't redraw the page.
struct PullOffset: ViewModifier {
    let scroll: SheetScroll
    func body(content: Content) -> some View { content.offset(y: scroll.pull).opacity(scroll.fade) }
}

/// Pull down to close, as a UIKit pan on the scroll view it sits in, working alongside the scroll view's own pan.
/// It starts only on a downward drag with the scroll view at the top, measures in the window (the player it moves
/// would shift its own coordinates), and always reports the end, cancelled touches too, which a SwiftUI drag over a
/// scroll view does not. The scroll view doesn't bounce, so the page moves as one.
struct PullToClose: UIViewRepresentable {
    let moved: (CGFloat) -> Void
    /// Translation and velocity down, in points and points per second.
    let ended: (CGFloat, CGFloat) -> Void

    func makeCoordinator() -> Pan { Pan() }
    func makeUIView(context: Context) -> UIView {
        let v = Finder()
        v.pan = context.coordinator
        return v
    }
    func updateUIView(_ uiView: UIView, context: Context) {
        context.coordinator.moved = moved
        context.coordinator.ended = ended
    }

    final class Pan: NSObject, UIGestureRecognizerDelegate {
        var moved: (CGFloat) -> Void = { _ in }
        var ended: (CGFloat, CGFloat) -> Void = { _, _ in }
        weak var scroll: UIScrollView?
        lazy var recognizer: UIPanGestureRecognizer = {
            let r = UIPanGestureRecognizer(target: self, action: #selector(pan(_:)))
            r.delegate = self
            return r
        }()

        @objc func pan(_ r: UIPanGestureRecognizer) {
            let t = max(0, r.translation(in: nil).y)
            switch r.state {
            case .changed: moved(t)
            case .ended: ended(t, r.velocity(in: nil).y)
            case .cancelled, .failed: ended(t, 0)
            default: break
            }
        }

        func gestureRecognizerShouldBegin(_ g: UIGestureRecognizer) -> Bool {
            guard let scroll, let r = g as? UIPanGestureRecognizer else { return false }
            let v = r.velocity(in: nil)
            // At the top, give or take 4pt: after opening, the list rests 1.3pt under it (seen on an iPhone 15 Pro
            // Max), and a strict test made every first swipe only scroll that last bit. The pull then pins it there.
            let top = -scroll.adjustedContentInset.top
            guard scroll.contentOffset.y <= top + 4, v.y > abs(v.x) else { return false }
            scroll.contentOffset.y = top
            return true
        }

        func gestureRecognizer(_ g: UIGestureRecognizer, shouldRecognizeSimultaneouslyWith other: UIGestureRecognizer) -> Bool { true }
    }

    private final class Finder: UIView {
        weak var pan: Pan?
        override func didMoveToWindow() {
            super.didMoveToWindow()
            var v = superview
            while let s = v, !(s is UIScrollView) { v = s.superview }
            guard let scroll = v as? UIScrollView, let pan, pan.scroll !== scroll else { return }
            scroll.bounces = false
            pan.scroll = scroll
            scroll.addGestureRecognizer(pan.recognizer)
        }
    }
}

/// Reads a page's scroll offset in a view of its own, so a scroll frame redraws only what follows the
/// offset (the wash's glow, the art's dimming) and not the page with its track list.
struct OffsetReader<Content: View>: View {
    let scroll: SheetScroll
    @ViewBuilder let content: (CGFloat) -> Content
    var body: some View { content(scroll.y) }
}

/// Status bar content colour for the screen under it: iOS 27's status bar placement; nil follows the theme.
/// Album and playlist pages: while the hero art is behind the status bar it's light, in either mode. Set through
/// the app and applied at the root, since a page inside a navigation stack can't set it itself.
struct HeroStatusBar: ViewModifier {
    @Environment(AppModel.self) private var app
    let overArt: Bool
    func body(content: Content) -> some View {
        content
            .onAppear { app.heroStatusBar = overArt }
            .onChange(of: overArt) { _, v in app.heroStatusBar = v }
            .onDisappear { app.heroStatusBar = false }
    }
}

struct StatusBarScheme: ViewModifier {
    let scheme: ColorScheme?
    func body(content: Content) -> some View {
        if #available(iOS 27, *) { content.toolbarColorScheme(scheme, for: .statusBar) } else { content }
    }
}

// MARK: Play on

enum PlayOn {
    /// The AirPlay output the audio is routed to, or nil while it plays on this iPhone (or its headphones).
    static func elsewhere() -> String? {
        AVAudioSession.sharedInstance().currentRoute.outputs.first { $0.portType == .airPlay }?.portName
    }
}

/// The devices glyph: a phone with a speaker cone beside a narrow speaker.
struct DevicesGlyph: Shape {
    func path(in r: CGRect) -> Path {
        let s = r.width / 24
        func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: r.minX + x * s, y: r.minY + y * s) }
        var path = Path()
        path.addRoundedRect(in: CGRect(origin: p(3, 3.5), size: CGSize(width: 11 * s, height: 17 * s)), cornerSize: CGSize(width: 2.5 * s, height: 2.5 * s))
        path.addEllipse(in: CGRect(origin: p(8.5 - 2.6, 14 - 2.6), size: CGSize(width: 5.2 * s, height: 5.2 * s)))
        path.move(to: p(8.5, 7.5)); path.addLine(to: p(8.5, 7.5))
        path.addRoundedRect(in: CGRect(origin: p(16.5, 8), size: CGSize(width: 5 * s, height: 12.5 * s)), cornerSize: CGSize(width: 1.5 * s, height: 1.5 * s))
        return path.strokedPath(StrokeStyle(lineWidth: 1.75 * s, lineCap: .round, lineJoin: .round))
    }
}

/// The SF Symbol for a kind of Coral device (phone, desktop, browser, tablet).
func deviceSymbol(_ kind: HubDeviceKind) -> String {
    switch kind {
    case .Phone: "iphone"
    case .Tablet: "ipad"
    case .Desktop: "display"
    case .Web: "globe"
    }
}

/// Where the music plays, as a sheet sized to its list: This iPhone, the user's other Coral devices that are online
/// (offline ones aren't listed), then AirPlay & Bluetooth, which opens the system route picker. A device being
/// switched to shows a spinner; the playing one, a tick and, if it has one, its volume.
struct PlayOnSheet: View {
    @Environment(Accent.self) private var accent
    @Environment(RemoteControl.self) private var remote
    @Environment(\.colorScheme) private var scheme
    @State private var height: CGFloat = 340

    private var light: Bool { scheme == .light }
    private var ink: Color { light ? Color(UIColor(hex: 0x111821)) : Color(UIColor(hex: 0xEEF2F6)) }
    private var secondary: Color { light ? Color(UIColor(hex: 0x4F5A67)) : accent.secondary }
    private var hairline: Color { light ? Color(UIColor(hex: 0x111821)).opacity(0.056) : Color.white.opacity(0.08) }

    var body: some View {
        VStack(spacing: 0) {
            Text("Play on").font(.headline).frame(maxWidth: .infinity).padding(.top, 22).padding(.bottom, 14)
                .accessibilityAddTraits(.isHeader).accessibilityIdentifier("play-on-title")
            let rows = remote.rows
            ForEach(Array(rows.enumerated()), id: \.element.id) { i, row in
                if i > 0 { hairline.frame(height: 1) }
                deviceRow(row)
                if row.active, row.supportsVolume, let v = remote.shownVolume { volumeRow(v, name: row.name) }
            }
            if remote.noOtherDevices, remote.connected {
                hairline.frame(height: 1)
                // Alone: 15/20, lined up with the device names, not tappable.
                Text("Open Coral on another device to play there.").font(.subheadline).foregroundStyle(secondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.leading, 48).padding(.trailing, 16).padding(.top, 11).padding(.bottom, 13)
            }
            hairline.frame(height: 1)
            HStack(spacing: 12) {
                Image(systemName: "airplay.video").font(.system(size: 17)).frame(width: 20)
                Text("AirPlay & Bluetooth").font(.callout).lineLimit(1)
                Spacer(minLength: 8)
                Image(systemName: "chevron.right").font(.system(size: 14, weight: .medium)).foregroundStyle(secondary)
            }
            .padding(.horizontal, 16).frame(height: 46)
            // The system draws the list: an invisible route picker takes the tap.
            .overlay { RoutePicker().accessibilityLabel("AirPlay & Bluetooth") }
        }
        .foregroundStyle(ink)
        .fixedSize(horizontal: false, vertical: true)
        // The sheet is as tall as its list.
        .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { height = $0 + 8 }
        .frame(maxHeight: .infinity, alignment: .top)
        .presentationDetents([.height(height)])
        .presentationDragIndicator(.visible)
    }

    private func deviceRow(_ row: RemoteControl.Row) -> some View {
        Button { remote.playOn(row.id) } label: {
            HStack(spacing: 12) {
                Image(systemName: deviceSymbol(row.kind)).font(.system(size: 17)).frame(width: 20)
                Text(row.name).font(.callout).lineLimit(1)
                Spacer(minLength: 8)
                if row.connecting {
                    Spinner(ring: accent.pageCoral.opacity(0.25), head: accent.pageCoral, diameter: 13.3, line: 2)
                        .frame(width: 20, height: 20)
                        .accessibilityLabel("Connecting to \(row.name)")
                } else if row.active {
                    Image(systemName: "checkmark").font(.system(size: 15, weight: .bold)).foregroundStyle(accent.pageCoral)
                }
            }
            .padding(.horizontal, 16).frame(height: 46).contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
        .accessibilityAddTraits(row.active ? .isSelected : [])
    }

    /// Under the playing device, its volume (only for devices that have one).
    private func volumeRow(_ v: Double, name: String) -> some View {
        HStack(spacing: 10) {
            Image(systemName: "speaker.fill").font(.system(size: 10))
            VolumeSlider(value: v, track: light ? Color(UIColor(hex: 0x111821)).opacity(0.126) : Color.white.opacity(0.18), fill: ink) {
                remote.changeVolume($0, send: $1)
            }
            Image(systemName: "speaker.wave.2.fill").font(.system(size: 12))
        }
        .foregroundStyle(secondary)
        .padding(.leading, 48).padding(.trailing, 16).frame(height: 46)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Volume on \(name)")
    }
}

/// The volume slider: a 4pt track, the filled part in ink, a 20pt white knob. Sends changes while dragging (at most
/// ten a second) and on release. Play on's volume row uses it.
/// `value` is the shown volume, and every change goes to `change(value, send)`: RemoteControl holds it (#306's hold)
/// and sends it when `send` is true.
struct VolumeSlider: View {
    let value: Double
    let track: Color
    let fill: Color
    var label = "Volume"
    var focused: AccessibilityFocusState<Bool>.Binding?
    let change: (Double, Bool) -> Void
    @State private var sent = Date.distantPast
    @State private var last: Double?

    var body: some View {
        let v = value
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(track).frame(height: 4)
                Capsule().fill(fill).frame(width: max(0, g.size.width * v), height: 4)
                Circle().fill(.white).frame(width: 20, height: 20).shadow(color: .black.opacity(0.35), radius: 2, y: 1)
                    .offset(x: g.size.width * v - 10)
            }
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0).onChanged { d in
                let x = min(1, max(0, d.location.x / max(1, g.size.width)))
                last = x
                let send = Date().timeIntervalSince(sent) > 0.1
                if send { sent = Date() }
                change(x, send)
            }.onEnded { _ in
                if let x = last { change(x, true) }
                last = nil
            })
        }
        .frame(height: 22)
        .accessibilityElement()
        .accessibilityLabel(label)
        .accessibilityValue("\(Int((v * 100).rounded())) percent")
        .accessibilityAdjustableAction { dir in
            change(min(1, max(0, v + (dir == .increment ? 0.1 : -0.1))), true)
        }
        .modifier(OptionalAccessibilityFocus(focused: focused))
    }
}

/// `.accessibilityFocused` when there is a binding.
private struct OptionalAccessibilityFocus: ViewModifier {
    let focused: AccessibilityFocusState<Bool>.Binding?
    func body(content: Content) -> some View {
        if let focused { content.accessibilityFocused(focused) } else { content }
    }
}

/// AVRoutePickerView with its own glyph hidden, so a row can look like the menu and still open the system picker.
private struct RoutePicker: UIViewRepresentable {
    func makeUIView(context: Context) -> AVRoutePickerView {
        let v = AVRoutePickerView()
        v.tintColor = .clear
        v.activeTintColor = .clear
        v.prioritizesVideoDevices = false
        return v
    }
    func updateUIView(_ uiView: AVRoutePickerView, context: Context) {}
}

/// An active shuffle or repeat sits on a 44pt glass circle (white .14; ink .091 on light).
struct ModeCircle: View {
    @Environment(\.colorScheme) private var scheme
    let on: Bool
    var size: CGFloat = 44
    var body: some View {
        Circle().fill(scheme == .light ? Color(UIColor(hex: 0x111821)).opacity(0.091) : Color.white.opacity(0.14))
            .frame(width: size, height: size).opacity(on ? 1 : 0)
    }
}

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
