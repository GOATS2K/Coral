import SwiftUI

/// The track, New playlist, then every playlist ("Already in it" with a check when it is).
struct AddToPlaylistSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    let track: Track

    var body: some View {
        let store = app.playlists
        VStack(spacing: 0) {
            HStack { Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg); Spacer() }
                .overlay { SheetTitle(text: "Add to playlist") }
                .frame(height: 44).padding(.horizontal, 16).padding(.top, 12)
            ScrollView {
                VStack(spacing: 0) {
                    HStack(spacing: 12) {
                        Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 6).frame(width: 40, height: 40)
                        VStack(alignment: .leading, spacing: 0) {
                            Text(track.title).font(.callout).lineLimit(1)
                            Text(track.artistLine).font(.footnote).foregroundStyle(SheetInk2.secondary).lineLimit(1)
                        }
                        Spacer()
                    }
                    .padding(.vertical, 10).padding(.horizontal, 12)
                    .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Theme.fg.opacity(0.06)))
                    .padding(.top, 8).padding(.bottom, 12)
                    Button {
                        dismiss()
                        let t = track
                        Task { try? await Task.sleep(for: .milliseconds(400)); app.nav.newPlaylist = NewPlaylistRequest(seed: t) }
                    } label: {
                        HStack(spacing: 14) {
                            Image(systemName: "plus").font(.system(size: 22)).foregroundStyle(scheme == .light ? Color.white : Theme.onCoral)
                                .frame(width: 48, height: 48).background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(accent.coral))
                            Text("New playlist").font(.body)
                            Spacer()
                        }
                        .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                    ForEach(store.list ?? []) { p in
                        let has = store.contains(p.id, track)
                        Button {
                            dismiss()
                            let notice = QueueNotice(artwork: app.catalog.artwork(track.album.id), text: "Added to \(p.name)",
                                                     undoPlaylist: PlaylistAdd(playlistId: p.id, trackId: track.id))
                            Task {
                                await store.add([track], to: p.id)
                                // Undo appears once the add has landed, so it has an entry to take out.
                                app.nav.queueNotice = notice
                            }
                        } label: {
                            HStack(spacing: 14) {
                                PlaylistArt(artworks: p.artworks, size: 48, radius: 8)
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(p.name).font(.body).lineLimit(1)
                                    Text(has ? "Already in it" : plural(Int(p.trackCount), "track")).font(.subheadline).foregroundStyle(SheetInk2.secondary)
                                }
                                Spacer()
                                if has { Image(systemName: "checkmark").font(.callout.weight(.semibold)).foregroundStyle(SheetInk2.secondary) }
                            }
                            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
                            .overlay(alignment: .bottom) { Theme.fg.opacity(0.14).frame(height: 0.5) }
                        }
                        .buttonStyle(RowStyle())
                        .disabled(has)
                        .accessibilityLabel(has ? "\(p.name), already in it" : "Add to \(p.name)")
                    }
                }
                .padding(.horizontal, 16).padding(.top, 12)
            }
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .task {
            await store.load()
            // Which playlists already have it.
            await withTaskGroup(of: Void.self) { g in
                for p in store.list ?? [] where store.details[p.id] == nil { g.addTask { await store.open(p.id) } }
            }
        }
    }
}

/// Sheet text on SheetColor.card (New playlist, Add to playlist), dark and light.
enum SheetInk2 {
    static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let secondary = dyn(UIColor(hex: 0x4F5A67), UIColor(hex: 0xB8C1CC))
    static let create = dyn(UIColor(hex: 0x7C403C), UIColor(hex: 0xFF8A7E))
}
