import SwiftUI

/// Every label: the biggest first, or A to Z with the index, and a field to find one.
struct LabelsPage: View {
    @Environment(AppModel.self) private var app
    @AppStorage("labelsByName") private var byName = false
    @State private var query = ""
    @State private var sorting = false
    @State private var jump: LetterJump?

    var body: some View {
        let l = app.facets.lists
        let q = query.trimmingCharacters(in: .whitespaces)
        let all = byName ? l.labelsByName : l.labels
        let shown = q.isEmpty ? all : all.filter { $0.name.localizedStandardContains(q) }
        let indexed = byName && q.isEmpty && all.count > 30
        ScrollViewReader { proxy in
            LibraryShell(route: .labels, title: "Labels", trailing: {
                SortButton(label: byName ? "Sort: name" : "Sort: most albums") { sorting = true }
                    .sortMenu("Sort labels", isPresented: $sorting, selection: $byName, options: [(false, "Most albums"), (true, "Name, A to Z")], trailing: true)
            }) {
                FindField(query: $query, prompt: "Find in labels").padding(.bottom, 8)
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(shown) { GroupRow(group: $0, route: .label($0.name)).id($0.name) }
                }
                .padding(.trailing, indexed ? 14 : 0)
                if shown.isEmpty, !q.isEmpty {
                    Text("No label matches “\(q)”.").font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, 12)
                } else if all.isEmpty {
                    Text("No labels yet.").font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, 12)
                }
            }
            .overlay(alignment: .trailing) { if indexed { LetterIndex(letters: ArtistGroups.rail) { jump = $0 } } }
            .onChange(of: jump) { _, j in
                guard let j, let from = ArtistGroups.rail.firstIndex(of: j.letter) else { return }
                let order = ArtistGroups.rail[from...]
                if let target = order.lazy.compactMap({ letter in all.first { ArtistGroups.letter($0.name) == letter } }).first ?? all.last {
                    proxy.scrollTo(target.name, anchor: .top)
                }
            }
        }
    }
}

/// One label: Play, Shuffle and its releases under their years, with catalogue numbers.
struct LabelPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    let name: String
    @AppStorage("libraryLayout") private var layout = "list"
    @State private var oldestFirst = false
    @State private var titleInBar = false

    var body: some View {
        let label = app.facets.label(name)
        let groups = LibraryFacets.byYear(label?.albums ?? [], oldestFirst: oldestFirst)
        LibraryShell(route: .label(name), title: name, trailing: {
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
                PlayShuffle(name: name, play: { play(label, shuffled: false) }, shuffle: { play(label, shuffled: true) }, fill: true)
                    .disabled(app.greyed(group: label)).opacity(app.greyed(group: label) ? 0.4 : 1)
                    .padding(.top, 14)
                LazyVStack(alignment: .leading, spacing: 0) {
                    ForEach(groups) { g in
                        Text(g.title).font(.title3.weight(.semibold)).monospacedDigit()
                            .padding(.top, 24).padding(.bottom, layout == "grid" ? 12 : 4).accessibilityAddTraits(.isHeader)
                        if layout == "grid" {
                            LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                                ForEach(g.albums) { a in AlbumCard(album: a, subtitle: subtitle(a), tinted: true) }
                            }
                        } else {
                            ForEach(g.albums) { a in LabelReleaseRow(album: a, catalog: app.facets.lists.catalog[a.id]) }
                        }
                    }
                }
            } else {
                Spinner(ring: Theme.track, head: Theme.dim).frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
    }

    /// In the grid, "CRIT120 · Break": the number is first, so a long name can't push it off the card.
    private func subtitle(_ a: Album) -> String {
        [app.facets.lists.catalog[a.id], a.artistLine].compactMap { $0 }.joined(separator: " · ")
    }

    private func line(_ l: AlbumGroup) -> String {
        let years = l.albums.map { Int($0.releaseYear) }.filter { $0 > 0 }
        guard let a = years.min(), let b = years.max() else { return l.countText }
        return "\(l.countText) · \(a == b ? String(a) : "\(a) to \(b)")"
    }

    private func play(_ l: AlbumGroup, shuffled: Bool) { Task { await app.play(l.albums, shuffled: shuffled, from: name, player: player) } }
}

/// A label's release: cover, name, artist, and the catalogue number at the right edge of every row. At the
/// accessibility text sizes the number goes under the artist.
private struct LabelReleaseRow: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dynamicTypeSize) private var typeSize
    let album: Album
    let catalog: String?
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
        .accessibilityLabel([album.name, album.artistLine, catalog.map { "catalogue number \($0)" }].compactMap { $0 }.joined(separator: ", "))
        .greyed(app.greyed(album: album.id))
    }

    @ViewBuilder private var number: some View {
        if let catalog {
            Text(catalog).font(.footnote).monospacedDigit().foregroundStyle(Theme.fg).lineLimit(1).fixedSize()
        }
    }
}

extension AppModel {
    /// Plays albums in the given order; shuffle takes 30 of them at random. (Design branch: the server will answer this
    /// in one call.)
    func play(_ albums: [Album], shuffled: Bool, from source: String, player: Player) async {
        let offline = reachability.offline
        let pick = Array((shuffled ? albums.shuffled() : albums).filter { !offline || downloads.hasAlbum($0.id) }.prefix(30))
        var tracks: [Track] = []
        if offline {
            tracks = pick.flatMap { offlineLibrary.tracks(album: $0.id) }
        } else if let api {
            let details = await withTaskGroup(of: (Int, AlbumDetail?).self) { g in
                for (i, a) in pick.enumerated() { g.addTask { (i, try? await api.run { try await $0.album(path: .init(albumId: a.id)).ok.body.json }) } }
                var out: [(Int, AlbumDetail?)] = []
                for await r in g { out.append(r) }
                return out.sorted { $0.0 < $1.0 }.compactMap(\.1)
            }
            tracks = details.flatMap { Track.albumOrder($0.tracks) }
        }
        guard !tracks.isEmpty else { return }
        player.shuffle = shuffled
        player.play(tracks: tracks, at: shuffled ? Int.random(in: 0..<tracks.count) : 0, from: source)
    }
}
