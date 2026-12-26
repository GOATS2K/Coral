import SwiftUI

/// A page of the Library tab: the tab's ground, "‹ Library", a large title that moves into the bar, and the content.
struct LibraryShell<Content: View, Trailing: View>: View {
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    let route: Route
    let title: String
    @ViewBuilder let trailing: () -> Trailing
    /// Follows the title's move into the bar (a page with two controls keeps one there, so the title fits).
    var titleInBar: Binding<Bool> = .constant(false)
    @ViewBuilder let content: () -> Content
    @State private var scrolled = false

    var body: some View {
        ScrollView(showsIndicators: false) {
            VStack(alignment: .leading, spacing: 0) {
                Text(title).font(.largeTitle.weight(.bold)).tracking(-0.7).lineLimit(2)
                    .padding(.bottom, 16).accessibilityAddTraits(.isHeader)
                content()
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .padding(.horizontal, 16).padding(.bottom, 190)
        }
        .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 40 } action: { _, v in
            withAnimation(.easeOut(duration: 0.18)) { scrolled = v; titleInBar.wrappedValue = v }
        }
        .safeAreaInset(edge: .top, spacing: 0) {
            PageBar(back: app.backTitle(route, in: section), title: scrolled ? title : nil, frosted: scrolled, trailing: trailing)
        }
        .background { AppBackground(active: app.nav.tab == section && app.nav.stacks[section]!.routes.last == route, glow: false) }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
        // A launch can open this page before the overview.
        .task(id: app.catalog.albums.count) { await app.facets.update(albums: app.catalog.albums) }
    }
}

extension LibraryShell where Trailing == EmptyView {
    init(route: Route, title: String, @ViewBuilder content: @escaping () -> Content) {
        self.init(route: route, title: title, trailing: { EmptyView() }, titleInBar: .constant(false), content: content)
    }
}

struct AlbumsLibraryPage: View {
    var body: some View {
        LibraryShell(route: .albums, title: "Albums", trailing: { AlbumsControls() }) { AlbumsPage() }
    }
}

struct ArtistsLibraryPage: View {
    @Environment(AppModel.self) private var app
    /// The A–Z index's latest pick (a fresh value each time, so the same letter jumps again).
    @State private var jump: LetterJump?
    var body: some View {
        LibraryShell(route: .artists, title: "Artists", trailing: { ArtistsSortButton() }) { ArtistsPage(jump: jump) }
            .overlay(alignment: .trailing) { LetterIndex(letters: app.catalog.artistIndex.all.letters) { jump = $0 } }
    }
}

/// "Find in labels": the Tracks page's field.
struct FindField: View {
    @Environment(\.colorScheme) private var scheme
    @Binding var query: String
    let prompt: String
    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: "magnifyingglass").font(.system(size: 16)).foregroundStyle(Theme.accessoryDim)
            TextField("", text: $query, prompt: Text(prompt).foregroundStyle(Theme.fg.opacity(0.7)))
                .font(.body).autocorrectionDisabled().textInputAutocapitalization(.never)
            if !query.isEmpty {
                Button { query = "" } label: {
                    Image(systemName: "xmark.circle.fill").foregroundStyle(Theme.accessoryDim).frame(width: 44, height: 44)
                }
                .padding(.trailing, -12).padding(.vertical, -6).accessibilityLabel("Clear")
            }
        }
        .padding(.horizontal, 12).padding(.vertical, 4).frame(minHeight: 36)
        .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(PagePill.fill(scheme == .light)))
    }
}

/// A label or genre: a 48pt mosaic, the name, how many albums.
struct GroupRow: View {
    @Environment(AppModel.self) private var app
    let group: AlbumGroup
    let route: Route
    var body: some View {
        Button { app.nav.path.append(route) } label: {
            HStack(spacing: 12) {
                GroupArt(artworks: group.artworks, size: 48, radius: 8)
                VStack(alignment: .leading, spacing: 0) {
                    Text(group.name).font(.body).lineLimit(1)
                    Text(group.countText).font(.subheadline).foregroundStyle(Theme.accessoryDim)
                }
                Spacer(minLength: 8)
                Chevron()
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(group.name), \(group.countText)")
        .greyed(app.greyed(group: group))
    }
}
