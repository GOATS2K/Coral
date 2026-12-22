import SwiftUI

// MARK: Add music

/// "Add to <playlist>": search the library, + on each track (a tick once added), Done.
struct AddMusicSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    let playlistId: String
    let name: String
    @State private var query = ""
    @State private var results: [Track] = []
    @State private var added: Set<String> = []
    @FocusState private var focused: Bool

    var body: some View {
        VStack(spacing: 0) {
            HStack { Spacer(); Button("Done") { dismiss() }.font(.headline).foregroundStyle(SheetInk2.create) }
                .overlay { SheetTitle(text: "Add to \(name)") }
                .frame(height: 44).padding(.horizontal, 16).padding(.top, 12)
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").font(.system(size: 16)).foregroundStyle(SheetInk2.secondary)
                TextField("", text: $query, prompt: Text("Artists, albums, tracks").foregroundStyle(SheetInk2.secondary))
                    .font(.body).focused($focused).autocorrectionDisabled().submitLabel(.search).tint(accent.coral)
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(SheetInk2.secondary) }
                        .accessibilityLabel("Clear")
                }
            }
            .padding(.horizontal, 12).padding(.vertical, 4).frame(minHeight: 40)
            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Theme.fg.opacity(0.08)))
            .padding(.horizontal, 16).padding(.top, 8)
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(results) { t in row(t) }
                }
                .padding(.horizontal, 16).padding(.top, 8)
            }
            .scrollDismissesKeyboard(.immediately)
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .onAppear {
            focused = true
            added = Set(app.playlists.details[playlistId]?.tracks.map(\.track.id) ?? [])
        }
        .task(id: query) {
            let q = query.trimmingCharacters(in: .whitespaces)
            guard !q.isEmpty else { results = []; return }
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled, let api = app.api else { return }
            let res = try? await api.run { try await $0.search(query: .init(query: q, limit: 40, _type: .tracks)).ok.body.json }
            if !Task.isCancelled { results = (res?.data.tracks ?? []).map(Track.init) }
        }
    }

    private func row(_ t: Track) -> some View {
        let on = added.contains(t.id)
        let light = scheme == .light
        return HStack(spacing: 12) {
            Cover(url: app.api?.url(app.catalog.artwork(t.album.id)?.small), radius: 6).frame(width: 40, height: 40)
            VStack(alignment: .leading, spacing: 0) {
                // 16/13.
                Text(t.title).font(.callout).lineLimit(1)
                Text(t.artistLine).font(.footnote).foregroundStyle(SheetInk2.secondary).lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            Button {
                guard !on else { return }
                added.insert(t.id)
                Task { await app.playlists.add([t], to: playlistId) }
            } label: {
                Image(systemName: on ? "checkmark" : "plus").font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                    .frame(width: 32, height: 32)
                    .background(Circle().fill(on ? AnyShapeStyle(accent.coral) : AnyShapeStyle(PagePill.fill(light))))
                    .overlay(Circle().strokeBorder(PagePill.sheen(light, hidden: on), lineWidth: 1))
                    .frame(width: 44, height: 44).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .padding(.trailing, -6)
            .accessibilityLabel(on ? "\(t.title), added" : "Add \(t.title)")
        }
        .padding(.vertical, 6).frame(minHeight: 56)
        .overlay(alignment: .bottom) { Theme.fg.opacity(0.14).frame(height: 0.5) }
    }
}
