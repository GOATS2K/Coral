import SwiftUI

// MARK: Tracks

struct TracksView: View {
    var query = ""

    var body: some View {
        CollectionPage(route: .tracks, title: "Tracks", trailing: { TracksSortButton() }) { TracksContent(query: query) }
    }
}

struct TracksSortButton: View {
    @AppStorage("tracksSort") private var sort = "title"
    @State private var sorting = false

    var body: some View {
        Button { sorting = true } label: {
            Image(systemName: "arrow.up.arrow.down").font(.system(size: 17, weight: .medium)).foregroundStyle(Theme.fg).frame(width: 44, height: 44)
        }
        .buttonStyle(IconButtonStyle()).accessibilityLabel("Sort tracks")
        .sortMenu("Sort by", isPresented: $sorting, selection: $sort, options: [("title", "Title"), ("artist", "Artist")])
    }
}

/// Find in tracks, the count, Play and Shuffle, and the rows.
struct TracksContent: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @AppStorage("tracksSort") private var sort = "title"
    @State private var query = ""
    /// The last search's result, made off the main thread after a short pause in typing.
    @State private var found: Found?

    init(query: String = "") { _query = State(initialValue: query) }

    struct Found {
        let query: String
        /// The list it was filtered from: a result for another sort or track list is never shown.
        let source: UUID
        let list: TrackList
    }

    /// What the search waits for: the text, and the list it searches.
    private struct SearchKey: Equatable {
        let query: String
        let list: UUID?
    }

    var body: some View {
        // Task 105: the downloaded tracks at once, until (or unless) the server's list arrives. Lists are built once
        // per sort and track list (LibraryTracks.prepare), and the search runs off the main thread: body only reads.
        let library = app.library
        let source = library.source
        let all = source == nil ? nil : library.lists[sort]
        let local = all != nil && library.showsLocal(sort)
        let q = query.trimmingCharacters(in: .whitespaces)
        // A search shows its result for this list. Until the first pause in typing that is the whole list; after a
        // new sort or track list, the spinner shows until the same text is found in the new list.
        let shown: TrackList? = if let all, !q.isEmpty, let found {
            found.source == all.id ? found.list : nil
        } else {
            all
        }
        VStack(alignment: .leading, spacing: 0) {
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
            if let all, let shown {
                // The server didn't answer: the downloaded tracks stay under the notice.
                if local, library.tracksError != nil, !app.reachability.offline {
                    LoadFailedNotice { Task { await library.loadTracks(force: true) } }.padding(.top, 20)
                }
                Text(plural(shown.tracks.count, "track")).font(.subheadline).foregroundStyle(accent.secondary)
                    .monospacedDigit().padding(.top, local && library.tracksError != nil && !app.reachability.offline ? 16 : 12)
                if !shown.tracks.isEmpty {
                    PlayShuffle(name: "all tracks", play: { startPlaying(player, shown.tracks, from: "Tracks", context: .tracks) },
                                shuffle: { startPlaying(player, shown.tracks, shuffled: true, from: "Tracks", context: .tracks) }, fill: true)
                        .padding(.top, 12)
                }
                LazyVStack(alignment: .leading, spacing: 0, pinnedViews: []) {
                    ForEach(shown.groups, id: \.letter) { g in
                        Text(g.letter).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.accessoryDim)
                            .frame(height: 38, alignment: .bottom).padding(.bottom, 2).accessibilityAddTraits(.isHeader)
                        // Keyed by track: keyed by place in the list, a search showed the old list's rows in places.
                        ForEach(shown.rows(g)) { r in
                            LibraryTrackRow(track: r.track, marked: local) { startPlaying(player, shown.tracks, at: r.index, from: "Tracks", context: .tracks) }
                        }
                    }
                }
                if all.tracks.isEmpty { Text("No tracks yet.").font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 20) }
            } else if source == nil, let e = library.tracksError {
                PageError(message: e) { Task { await library.loadTracks(force: true) } }.padding(.top, 20)
            } else {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        .task { await library.loadTracks() }
        // The list for this sort and these tracks, built off the main thread once.
        .task(id: TrackListKey(source: source, sort: sort)) { await library.prepare(sort: sort) }
        .task(id: SearchKey(query: q, list: all?.id)) { await search(q, in: all) }
        // A failed load tries again when the network comes back or the app is back online. The path can come
        // back while `offline` is still true, and the app can go offline with the path never dropping, so both count.
        .onChange(of: app.reachability.networkReturned) { retryIfFailed() }
        .onChange(of: app.reachability.offline) { _, off in if !off { retryIfFailed() } }
    }

    private struct TrackListKey: Equatable {
        let source: LibraryTracks.Source?
        let sort: String
    }

    /// Filters `list` off the main thread after a short pause in typing; a new keystroke cancels the wait.
    private func search(_ q: String, in list: TrackList?) async {
        guard !q.isEmpty else { found = nil; return }
        // The list for this sort is still being built: keep the last result, so the new list is searched at once.
        guard let list else { return }
        // Only typing waits: a new sort or track list searches the same text at once.
        if found?.query != q {
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled else { return }
        }
        let result = await Task.detached(priority: .userInitiated) { list.filtered(q) }.value
        guard !Task.isCancelled else { return }
        found = Found(query: q, source: list.id, list: result)
    }

    private func retryIfFailed() {
        guard app.library.tracksError != nil, !app.reachability.offline else { return }
        Task { await app.library.loadTracks(force: true) }
    }
}
