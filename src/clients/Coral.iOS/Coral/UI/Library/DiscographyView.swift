import SwiftUI
import UIKit

// MARK: Discography

/// Discography: every type by default, in sections (Albums, EPs, Singles, Featured in, Remixer in,
/// Appears in), newest first. Chips only filter: picking one collapses the row to ✕ and that chip. A chip shows
/// only for a group with releases; with a single group there are no chips.
struct DiscographyView: View {
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let id: String
    let name: String
    @State var filter: String
    /// The filter the page was opened with: its route in the path, for the back title (the chip changes `filter`).
    private let opened: String
    @State private var detail: ArtistDetail?
    @State private var error: String?
    @State private var oldestFirst = false
    @State private var reload = 0
    @State private var scrolled = false
    /// Grid or list, remembered for the whole app.
    @AppStorage("libraryLayout") private var layout = "list"

    init(id: String, name: String, filter: String = "All") {
        self.id = id; self.name = name; opened = filter; _filter = State(initialValue: filter)
    }

    var body: some View {
        // Offline, the library's releases (greyed where nothing is on the phone).
        let offline = app.reachability.offline
        let own = detail.map { ReleaseGroup.own($0.releases) } ?? ReleaseGroup.own(app.catalog.artists.first { $0.id == id }?.albums ?? [])
        let groups = own + (detail.map { ReleaseGroup.others($0) }
            ?? (offline ? ReleaseGroup.others(offline: id, own: app.catalog.artists.first { $0.id == id }?.albums ?? [], library: app.offlineLibrary) : []))
        let shown = (filter == "All" ? groups : groups.filter { $0.title == filter })
            .map { g in ReleaseGroup(title: g.title, albums: oldestFirst ? g.albums.reversed() : g.albums) }
        let isOwn = Set(own.flatMap(\.albums).map(\.id))
        // Own releases "EP · 2022"; Featured in and Remixer in "Main Artist · 2023"; Appears in "Compilation · 2022".
        let subtitle: (String, Album) -> String = { group, a in
            if isOwn.contains(a.id) { return ReleaseGroup.kindYear(a) }
            let lead = group == "Appears in" ? "Compilation" : a.artistLine
            return [lead, yearText(a)].filter { !$0.isEmpty }.joined(separator: " · ")
        }
        GeometryReader { geo in
            ZStack(alignment: .top) {
                Wash(glow: accent.glow, height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom, glowY: -200, page: true)
                    .ignoresSafeArea()
                ScrollView(showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 0) {
                        Text("Discography").font(.largeTitle.weight(.bold)).tracking(-0.68).accessibilityAddTraits(.isHeader)
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 8) {
                                if filter == "All" {
                                    // No chips when there's only one group, so a filter is never empty or pointless.
                                    if groups.count > 1 { ForEach(groups, id: \.title) { g in chip(g.title) } }
                                } else {
                                    clearChip
                                    chip(filter)
                                }
                            }
                            .padding(.horizontal, 16)
                        }
                        // The chips keep 44pt hit targets but draw 34pt: take the difference back.
                        .padding(.horizontal, -16).padding(.top, 12 - 5).padding(.bottom, -5)
                        ForEach(shown, id: \.title) { g in
                            VStack(alignment: .leading, spacing: 0) {
                                PageSectionHeader(title: g.title)
                                if layout == "grid" {
                                    LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                                        ForEach(g.albums) { a in AlbumCard(album: a, subtitle: subtitle(g.title, a), tinted: true) }
                                    }
                                } else {
                                    LazyVStack(spacing: 0) {
                                        ForEach(g.albums) { a in ReleaseRow(album: a, subtitle: subtitle(g.title, a), art: 72) }
                                    }
                                }
                            }
                            .padding(.top, 24)
                        }
                        if offline, groups.isEmpty { NotDownloaded(noun: "artist") { reload += 1 }.padding(.top, 20) }
                        if let error, !offline { PageError(message: error) { self.error = nil; reload += 1 }.padding(.top, 20) }
                        if detail == nil, error == nil, !offline { Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30) }
                    }
                    // The last row rests above BottomScrim (190pt).
                    .padding(.horizontal, 16).padding(.top, 3).padding(.bottom, 190)
                }
                .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 44 } action: { _, v in
                    withAnimation(.easeOut(duration: 0.18)) { scrolled = v }
                }
                .safeAreaInset(edge: .top, spacing: 0) {
                    PageBar(back: app.backTitle(.discography(id, name, filter: opened), in: section), title: scrolled ? "Discography" : nil, frosted: scrolled, trailing: { controls })
                }
            }
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
        .onAppear { lighting?.lightPage(app.api?.url(ArtistView.cover(app.catalog.artists.first { $0.id == id }?.albums ?? [])?.medium), in: section) }
        .task(id: "\(reload) \(app.reachability.offline)") {
            guard !app.reachability.offline else { return }
            do { detail = try await app.api?.run { try await $0.artist(path: .init(artistId: id)).ok.body.json }; error = nil } catch { self.error = error.localizedDescription }
            if let d = detail { lighting?.lightPage(app.api?.url(ArtistView.cover(d.releases)?.medium), in: section) }
        }
    }

    private func chip(_ title: String) -> some View {
        let on = filter == title
        let light = scheme == .light
        return Button { withAnimation(.easeOut(duration: 0.18)) { filter = title } } label: {
            Text(title).font(.subheadline.weight(.semibold))
                .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                .padding(.horizontal, 14).padding(.vertical, 4).frame(minHeight: 34)
                .background(Capsule().fill(on ? AnyShapeStyle(accent.pageCoral) : AnyShapeStyle(PagePill.fill(light))))
                .overlay(Capsule().strokeBorder(PagePill.sheen(light, hidden: on), lineWidth: 1))
                .frame(minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityAddTraits(on ? .isSelected : [])
    }

    /// ✕ goes back to every release.
    private var clearChip: some View {
        let light = scheme == .light
        return Button { withAnimation(.easeOut(duration: 0.18)) { filter = "All" } } label: {
            Image(systemName: "xmark").font(.system(size: 14, weight: .semibold)).foregroundStyle(Theme.fg)
                .frame(width: 34, height: 34)
                .background(Circle().fill(PagePill.fill(light)))
                .overlay(Circle().strokeBorder(PagePill.sheen(light), lineWidth: 1))
                .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .padding(.horizontal, -5)
        .accessibilityLabel("Show all releases")
    }

    /// Sort, then the grid/list switch in a glass capsule.
    private var controls: some View {
        HStack(spacing: 4) {
            Button { oldestFirst.toggle() } label: {
                Image(systemName: "arrow.up.arrow.down").font(.system(size: 18, weight: .medium)).frame(width: 44, height: 44)
            }
            .buttonStyle(IconButtonStyle())
            .accessibilityLabel(oldestFirst ? "Sort: oldest first" : "Sort: newest first")
            HStack(spacing: 2) {
                segment("square.grid.2x2", "grid", "Grid")
                segment("layout-list", "list", "List")
            }
            .padding(4)
            .background(LgGlass())
        }
    }

    private func segment(_ symbol: String, _ value: String, _ label: String) -> some View {
        let on = layout == value
        let light = scheme == .light
        return Button { layout = value } label: {
            Group {
                if symbol == "layout-list" {
                    Image(symbol).resizable().renderingMode(.template).frame(width: 20, height: 20)
                } else {
                    Image(systemName: symbol).font(.system(size: 17, weight: .medium))
                }
            }
            .foregroundStyle(Theme.fg)
                .frame(width: 44, height: 36)
                .background(Capsule().fill(on ? AnyShapeStyle(PagePill.fill(light)) : AnyShapeStyle(Color.clear)))
                .overlay(Capsule().strokeBorder(PagePill.sheen(light, hidden: !on), lineWidth: 1))
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel(label)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// Release row: cover (64pt on the artist page, 72pt in the discography) with the card shadow, 17pt title,
/// 15pt kind · year, 8pt above and below the cover, no separator.
struct ReleaseRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let album: Album
    let subtitle: String
    let art: CGFloat
    var body: some View {
        Button { app.nav.path.append(.album(album.id)) } label: {
            HStack(spacing: 14) {
                Cover(url: app.api?.url(album.artworks?.small), radius: 10, cardShadow: true).frame(width: art, height: art)
                VStack(alignment: .leading, spacing: 0) {
                    Text(album.name).font(.body).lineLimit(1)
                    LeadYear(text: subtitle).font(.subheadline).foregroundStyle(accent.secondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(height: art + 16)
            .contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(album.name), \(subtitle)")
        .greyed(app.greyed(album: album.id))
    }
}

/// Glass pill (See discography, Show more): 40pt, 15pt semibold.
struct GlassPill: View {
    @Environment(\.colorScheme) private var scheme
    let title: String
    let action: () -> Void
    var body: some View {
        let light = scheme == .light
        Button(action: action) {
            Text(title).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.fg)
                .padding(.horizontal, 20).padding(.vertical, 4).frame(minHeight: 40)
                .background(Capsule().fill(PagePill.fill(light)))
                .overlay(Capsule().strokeBorder(PagePill.sheen(light), lineWidth: 1))
                .frame(minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .padding(.vertical, -2)
    }
}
