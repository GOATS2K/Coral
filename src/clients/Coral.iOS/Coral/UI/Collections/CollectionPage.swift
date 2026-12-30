import SwiftUI

// The Playlists tab's library pages and Home's Recently added: Favourites, Tracks, Recently played and Recently
// added. They share one shell: the page wash,
// "‹ Back", a 34pt title, and the content under it.

/// A large-title page: the bar shows the title once it scrolls under it.
struct CollectionPage<Content: View, Trailing: View>: View {
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Accent.self) private var accent
    let route: Route
    let title: String
    @ViewBuilder let trailing: () -> Trailing
    @ViewBuilder let content: () -> Content
    @State private var scrolled = false

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .top) {
                Wash(glow: accent.glow, height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom, glowY: -200, page: true)
                    .ignoresSafeArea()
                ScrollView(showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 0) {
                        Text(title).font(.largeTitle.weight(.bold)).tracking(-0.68).lineLimit(2)
                            .accessibilityAddTraits(.isHeader)
                        content()
                    }
                    .padding(.horizontal, 16).padding(.top, 3).padding(.bottom, 150)
                }
                .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 44 } action: { _, v in
                    withAnimation(.easeOut(duration: 0.18)) { scrolled = v }
                }
                .safeAreaInset(edge: .top, spacing: 0) {
                    PageBar(back: app.backTitle(route, in: section), title: scrolled ? title : nil, frosted: scrolled, trailing: trailing)
                }
            }
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
    }
}

extension CollectionPage where Trailing == EmptyView {
    init(route: Route, title: String, @ViewBuilder content: @escaping () -> Content) {
        self.init(route: route, title: title, trailing: { EmptyView() }, content: content)
    }
}

/// Track row: 44pt cover, 17pt title, 15pt artist, ··· with the track menu; 60pt with a hairline.
struct LibraryTrackRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.dynamicTypeSize) private var size
    let track: Track
    /// When the load failed, the downloaded tracks shown in place of the library carry the ↓ mark.
    var marked = false
    /// Set while the Tracks page filters or sorts by key or BPM: the row shows both, in this notation.
    var facts: KeyNotation?
    let action: () -> Void

    var body: some View {
        let playing = player.current?.track.id == track.id
        HStack(spacing: 4) {
            Button(action: action) {
                HStack(spacing: 12) {
                    Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 6).frame(width: 44, height: 44)
                        .overlay { if playing { ArtPlayingBars(radius: 6) } }
                    VStack(alignment: .leading, spacing: 1) {
                        Text(track.title).font(.callout.weight(playing ? .semibold : .regular)).lineLimit(1)
                            .foregroundStyle(playing ? accent.playingText : Theme.fg)
                        Text(track.artistLine).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                        if let facts, size.isAccessibilitySize { TrackFacts(track: track, notation: facts, dim: accent.secondary) }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    if let facts, !size.isAccessibilitySize { TrackFacts(track: track, notation: facts, dim: accent.secondary) }
                    if marked { TrackDownloadMark(trackId: track.id, item: nil, always: true) }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
            .accessibilityAddTraits(playing ? .isSelected : [])
            Menu { TrackMenuItems(track: track) } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, -12)
            .accessibilityLabel("More options for \(track.title)")
        }
        .padding(.vertical, 6).frame(minHeight: 60)
        .overlay(alignment: .bottom) { Hairline() }
    }
}

/// A track's key over its BPM at the end of a row, lined up with the title and the artist. At the accessibility sizes one
/// line under the artist.
struct TrackFacts: View {
    @Environment(\.dynamicTypeSize) private var size
    let track: Track
    let notation: KeyNotation
    let dim: Color

    var body: some View {
        Group {
            if size.isAccessibilitySize {
                Text(track.keyAndBpm(notation))
            } else {
                VStack(alignment: .trailing, spacing: 3) {
                    Text(track.keyText(notation) ?? " ").foregroundStyle(Theme.fg)
                    Text(track.bpmText ?? " ")
                }
                .lineLimit(1).fixedSize()
            }
        }
        .font(.footnote).monospacedDigit().foregroundStyle(dim)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(track.keyAndBpmSpoken(notation))
    }
}

/// The coral-on-glass segmented control.
struct PageSegments<Value: Hashable>: View {
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @Binding var selection: Value
    let options: [(Value, String)]

    var body: some View {
        let light = scheme == .light
        HStack(spacing: 0) {
            ForEach(options, id: \.0) { value, label in
                let on = selection == value
                Button { withAnimation(.easeOut(duration: 0.18)) { selection = value } } label: {
                    Text(label).font(.subheadline.weight(on ? .semibold : .regular))
                        .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                        .frame(maxWidth: .infinity).padding(.vertical, 4).frame(minHeight: 32)
                        .background(Capsule().fill(on ? AnyShapeStyle(accent.pageCoral) : AnyShapeStyle(Color.clear)))
                        .contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .accessibilityAddTraits(on ? .isSelected : [])
                .accessibilityIdentifier("segment-\(label)")
            }
        }
        .padding(3)
        .background(Capsule().fill(PagePill.fill(light)))
        .overlay(Capsule().strokeBorder(PagePill.sheen(light), lineWidth: 1))
        .frame(minHeight: 44)
    }
}

@MainActor func startPlaying(_ player: Player, _ tracks: [Track], at i: Int = 0, shuffled: Bool = false, from source: String,
                             context: PlaybackContext) {
    guard !tracks.isEmpty else { return }
    player.shuffle = shuffled
    player.play(tracks: tracks, at: shuffled ? Int.random(in: 0..<tracks.count) : i, from: source, context: context)
}

/// A section title over a two-column grid of cards (Recently played, Recently added).
struct CardSection<Cards: View>: View {
    let title: String
    @ViewBuilder let cards: () -> Cards
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(title).font(.title2.weight(.bold)).tracking(-0.3).accessibilityAddTraits(.isHeader)
                .padding(.bottom, 12)
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], alignment: .leading, spacing: 20) {
                cards()
            }
        }
        .padding(.top, 20)
    }
}
