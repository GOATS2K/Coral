import SwiftUI

/// Every label: the biggest first, or A to Z with the index, and a field to find one.
struct LabelsPage: View {
    @Environment(AppModel.self) private var app
    @AppStorage("labelsByName") private var byName = false
    @State private var query = ""
    /// The labels that match `query`; nil: no text, or its first answer isn't here yet.
    @State private var found: [AlbumGroup]?
    @State private var sorting = false
    @State private var jump: LetterJump?

    private struct Search: Equatable { let text: String; let byName: Bool; let labels: Int }

    var body: some View {
        let l = app.catalog.facets.lists
        let text = query.trimmingCharacters(in: .whitespaces)
        let all = byName ? l.labelsByName : l.labels
        let shown = found ?? all
        let indexed = byName && text.isEmpty && all.count > 30
        ScrollViewReader { proxy in
            LibraryShell(route: .labels, title: "Labels", trailing: {
                SortButton(label: byName ? "Sort: name" : "Sort: most albums") { sorting = true }
                    .sortMenu("Sort labels", isPresented: $sorting, selection: $byName, options: [(false, "Most albums"), (true, "Name, A to Z")], trailing: true)
            }) {
                FindField(query: $query, prompt: "Find in labels").padding(.bottom, 8)
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(shown) { GroupRow(group: $0).id($0.key) }
                }
                .padding(.trailing, indexed ? 14 : 0)
                if shown.isEmpty {
                    Text(all.isEmpty ? "No labels yet." : "No label matches “\(text)”.")
                        .font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, 12)
                }
            }
            .overlay(alignment: .trailing) { if indexed { LetterIndex(letters: ArtistGroups.rail) { jump = $0 } } }
            .onChange(of: jump) { _, j in
                // A letter with no labels goes to the next one that has some.
                guard let j, let from = ArtistGroups.rail.firstIndex(of: j.letter) else { return }
                if let target = ArtistGroups.rail[from...].lazy.compactMap({ l.firstLabel[$0] }).first ?? all.last?.key {
                    proxy.scrollTo(target, anchor: .top)
                }
            }
        }
        .task(id: Search(text: text, byName: byName, labels: all.count)) {
            guard !text.isEmpty else { return found = nil }
            let matches = await Task.detached(priority: .userInitiated) { all.filter { $0.name.localizedStandardContains(text) } }.value
            if !Task.isCancelled { found = matches }
        }
    }
}

/// One label: Play, Shuffle and its releases under their years, with catalogue numbers.
struct LabelPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    let key: GroupKey
    let name: String
    @AppStorage("libraryLayout") private var layout = "list"
    @State private var oldestFirst = false
    @State private var titleInBar = false

    var body: some View {
        let label = app.catalog.facets.lists.group(key, name: name)
        LibraryShell(route: .group(key, name), title: name, trailing: {
            HStack(spacing: 4) {
                if !titleInBar { Button { oldestFirst.toggle() } label: {
                    Image(systemName: "arrow.up.arrow.down").font(.system(size: 17, weight: .medium)).frame(width: 44, height: 44)
                }
                .buttonStyle(IconButtonStyle())
                .accessibilityLabel(oldestFirst ? "Sort: oldest first" : "Sort: newest first") }
                LayoutSwitch()
            }
        }, titleInBar: $titleInBar) {
            if let label {
                Text(line(label)).font(.subheadline).foregroundStyle(Theme.accessoryDim).monospacedDigit().padding(.top, -14)
                GroupPlayButtons(group: label, oldestFirst: oldestFirst).padding(.top, 14)
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(oldestFirst ? label.oldest : label.newest) { g in
                        Text(g.title).font(.title3.weight(.semibold)).monospacedDigit()
                            .padding(.top, 24).padding(.bottom, layout == "grid" ? 12 : 4).accessibilityAddTraits(.isHeader)
                        if layout == "grid" {
                            LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                                ForEach(g.albums) { a in AlbumCard(album: a, subtitle: subtitle(a), tinted: true) }
                            }
                        } else {
                            ForEach(g.albums) { a in LabelReleaseRow(album: a) }
                        }
                    }
                }
            }
        }
    }

    /// In the grid, "CRIT120 · Break": the number is first, so a long name can't push it off the card.
    private func subtitle(_ a: Album) -> String {
        [a.catalogNumber, a.artistLine].compactMap { $0 }.joined(separator: " · ")
    }

    private func line(_ l: AlbumGroup) -> String {
        guard let a = l.oldest.first?.year, let b = l.newest.first?.year else { return l.countText }
        return "\(l.countText) · \(a == b ? String(a) : "\(a) to \(b)")"
    }
}

/// A label's release: cover, name, artist, and the catalogue number at the right edge of every row. At the
/// accessibility text sizes the number goes under the artist.
private struct LabelReleaseRow: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dynamicTypeSize) private var typeSize
    let album: Album
    var body: some View {
        let below = typeSize.isAccessibilitySize
        Button { app.nav.path.append(.album(album.id)) } label: {
            HStack(spacing: 12) {
                Cover(url: app.api?.url(album.artworks?.small), radius: 8).frame(width: 56, height: 56)
                VStack(alignment: .leading, spacing: 1) {
                    Text(album.name).font(.body).lineLimit(below ? 2 : 1)
                    Text(album.artistLine).font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                    if below { number }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                if !below { number }
            }
            .padding(.vertical, 8).frame(minHeight: 72).contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel([album.name, album.artistLine, album.catalogNumber.map { "catalogue number \($0)" }].compactMap { $0 }.joined(separator: ", "))
        .greyed(app.greyed(album: album.id))
    }

    @ViewBuilder private var number: some View {
        if let number = album.catalogNumber {
            Text(number).font(.footnote).monospacedDigit().foregroundStyle(Theme.fg).lineLimit(1).fixedSize()
        }
    }
}
