import SwiftUI

/// Search across artists, albums and tracks, over a frosted veil.
struct SearchView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @State private var query = ""
    @State private var result: SearchResult?
    @State private var searching = false
    @State private var error: String?
    @FocusState private var focused: Bool

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 8) {
                HStack(spacing: 8) {
                    Image(systemName: "magnifyingglass").font(.system(size: 17)).foregroundStyle(Theme.dim)
                    TextField("Search your library", text: $query)
                        .font(.system(size: 17))
                        .focused($focused)
                        .submitLabel(.search)
                        .autocorrectionDisabled()
                        .textInputAutocapitalization(.never)
                    if !query.isEmpty {
                        Button { query = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(Theme.dim) }
                            .accessibilityLabel("Clear")
                    }
                }
                .padding(.horizontal, 12)
                .frame(height: 44)
                .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Theme.glass))
                .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(Theme.edge))
                Button("Cancel") { close() }
                    .font(.system(size: 16)).foregroundStyle(accent.coral).padding(.horizontal, 8).frame(height: 44)
            }
            .padding(.horizontal, 12).padding(.top, 10).padding(.bottom, 8)

            ScrollView {
                results.padding(.horizontal, 24).padding(.top, 8).padding(.bottom, 120)
            }
            .scrollDismissesKeyboard(.immediately)
        }
        .background { Rectangle().fill(.ultraThinMaterial).overlay(Theme.sticky).ignoresSafeArea() }
        .onAppear { focused = true }
        .task(id: query) { await search() }
    }

    @ViewBuilder private var results: some View {
        let term = query.trimmingCharacters(in: .whitespaces)
        if term.isEmpty {
            note("Search artists, albums and tracks.")
        } else if let error {
            note(error)
        } else if let r = result {
            if r.artists.isEmpty && r.albums.isEmpty && r.tracks.isEmpty {
                note(searching ? "Searching…" : "Nothing in your library matches “\(term)”.")
            } else {
                VStack(alignment: .leading, spacing: 40) {
                    if !r.artists.isEmpty {
                        VStack(alignment: .leading, spacing: 0) {
                            SectionTitle(title: "Artists")
                            ForEach(r.artists.prefix(12)) { a in
                                let n = app.artists.first { $0.id == a.id }?.albums.count
                                ArtistRow(id: a.id, name: highlight(a.name, term, accent.coral), plainName: a.name, detail: n.map { plural($0, "album") })
                                    .simultaneousGesture(TapGesture().onEnded { app.searchOpen = false })
                            }
                        }
                    }
                    if !r.albums.isEmpty {
                        VStack(alignment: .leading, spacing: 0) {
                            SectionTitle(title: "Albums")
                            AlbumRail(albums: r.albums, small: true)
                                .simultaneousGesture(TapGesture().onEnded { app.searchOpen = false })
                        }
                    }
                    if !r.tracks.isEmpty {
                        VStack(alignment: .leading, spacing: 0) {
                            SectionTitle(title: "Tracks")
                            ForEach(Array(r.tracks.prefix(30).enumerated()), id: \.element.id) { i, t in
                                CoverTrackRow(track: t, title: highlight(t.title, term, accent.coral),
                                              detail: Text("\(highlight(t.artistLine, term, accent.coral)) · \(t.album.name)")) {
                                    player.play(tracks: [t], from: t.album.name)
                                    app.searchOpen = false
                                    app.nowPlayingOpen = true
                                }
                            }
                        }
                    }
                }
            }
        } else {
            note("Searching…")
        }
    }

    private func note(_ s: String) -> some View {
        Text(s).font(.system(size: 15)).foregroundStyle(Theme.dim).frame(maxWidth: .infinity, alignment: .leading)
    }

    private func close() {
        focused = false
        app.searchOpen = false
    }

    private func search() async {
        let term = query.trimmingCharacters(in: .whitespaces)
        guard !term.isEmpty, let api = app.api else { result = nil; return }
        try? await Task.sleep(for: .milliseconds(220))
        guard !Task.isCancelled else { return }
        searching = true
        defer { searching = false }
        do {
            let page: Paginated<SearchResult> = try await api.get("api/search", query: ["query": term, "limit": "60"])
            guard !Task.isCancelled else { return }
            result = page.data
            error = nil
        } catch {
            if !Task.isCancelled { self.error = error.localizedDescription }
        }
    }
}
