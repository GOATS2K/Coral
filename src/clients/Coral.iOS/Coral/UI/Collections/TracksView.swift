import SwiftUI

// MARK: Tracks

struct TracksView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @AppStorage("tracksSort") private var sort = "title"
    @State private var query = ""
    @State private var sorting = false

    init(query: String = "") { _query = State(initialValue: query) }

    var body: some View {
        // The lists are made in LibraryTracks: body only reads. The rows of the last sort or text stay until the next
        // ones are here.
        let library = app.library
        let order = app.catalog.albumOrder
        let shown = order.usable(tracks: sort)
        let asked = TrackQuery(sort: shown, find: query)
        CollectionPage(route: .tracks, title: "Tracks", trailing: {
            Button { sorting = true } label: {
                Image(systemName: "arrow.up.arrow.down").font(.system(size: 17, weight: .medium)).foregroundStyle(Theme.fg).frame(width: 44, height: 44)
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("Sort tracks")
            .sortMenu("Sort by", isPresented: $sorting, selection: Binding { shown } set: { sort = $0 },
                      options: [("title", "Title"), ("artist", "Artist")] + (order.datesMark == nil ? [] : [(TrackQuery.modified, "Recently modified")]))
        }) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").font(.system(size: 16)).foregroundStyle(accent.secondary)
                TextField("", text: $query, prompt: Text("Find in tracks").foregroundStyle(Theme.fg.opacity(0.7)))
                    .font(.body).autocorrectionDisabled().textInputAutocapitalization(.never)
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(accent.secondary) }
                        .accessibilityLabel("Clear")
                }
            }
            .padding(.horizontal, 12).padding(.vertical, 4).frame(minHeight: 36)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(PagePill.fill(scheme == .light)))
            .padding(.top, 14)
            if let list = library.list {
                let local = list.source == .downloaded
                // The server didn't answer: the downloaded tracks stay under the notice.
                let failed = local && library.tracksError != nil && !app.reachability.offline
                if failed { LoadFailedNotice { Task { await library.resume() } }.padding(.top, 20) }
                // An empty library says only "No tracks"; a search with no match keeps its count.
                Text(!local && library.total == 0 ? "No tracks" : plural(list.total, "track"))
                    .font(.subheadline).foregroundStyle(accent.secondary).monospacedDigit().padding(.top, failed ? 16 : 12)
                if !list.tracks.isEmpty {
                    PlayShuffle(name: "all tracks", play: { app.trackShuffle.start(.play, from: list, player: player) },
                                shuffle: { app.trackShuffle.start(.shuffle, from: list, player: player) }, fill: true)
                        .padding(.top, 12)
                }
                LazyVStack(alignment: .leading, spacing: 0, pinnedViews: []) {
                    ForEach(list.groups) { g in
                        if let letter = g.letter {
                            Text(letter).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.accessoryDim)
                                .frame(minHeight: 38, alignment: .bottom).padding(.bottom, 2).accessibilityAddTraits(.isHeader)
                        } else {
                            Color.clear.frame(height: 12).accessibilityHidden(true)
                        }
                        // Keyed by track: keyed by place in the list, a search showed the old list's rows in places.
                        ForEach(list.rows(g)) { r in
                            LibraryTrackRow(track: r.track, marked: local) {
                                app.trackShuffle.start(.row(r.track, at: r.index), from: list, player: player)
                            }
                            .onAppear { if r.index >= list.tracks.count - LibraryTracks.ahead { library.more() } }
                        }
                    }
                    if library.loadingMore {
                        Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 20)
                    }
                }
            } else if let e = library.tracksError {
                PageError(message: e) { Task { await library.resume() } }.padding(.top, 20)
            } else {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        .task(id: asked) { await library.show(asked) }
        .task(id: library.downloadedVersion) { await library.downloadsChanged() }
        // The list loads again when the network comes back or the app is back online. The path can come back while
        // `offline` is still true, and the app can go offline with the path never dropping, so both count.
        .onChange(of: app.reachability.networkReturned) { resume() }
        .onChange(of: app.reachability.offline) { _, off in if !off { resume() } }
    }

    private func resume() {
        guard !app.reachability.offline else { return }
        Task { await app.library.resume() }
    }
}
