import SwiftUI

// MARK: Sheets

/// Cancel, New playlist, Create; the cover, the name field and what it starts with.
struct NewPlaylistSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    let seed: Track?
    @State private var name = ""
    @State private var saving = false
    @FocusState private var focused: Bool

    var body: some View {
        let ok = !name.trimmingCharacters(in: .whitespaces).isEmpty && !saving
        VStack(spacing: 0) {
            SheetBar(title: "New playlist") {
                Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg)
            } trailing: {
                Button("Create") { create() }.font(.headline).foregroundStyle(ok ? SheetInk2.create : NewPlaylistInk.disabled).disabled(!ok)
            }
            // Above the keyboard there is little room for large text: the buttons stay and the rest scrolls.
            ScrollView {
                VStack(spacing: 0) {
                    Group {
                        if let seed {
                            Cover(url: app.api?.url(app.catalog.artwork(seed.album.id)?.medium), radius: 16)
                        } else {
                            // A glass tile with a note: the field's fill and edge; the glyph #B8C1CC / #4F5A67.
                            Image("music-notes").resizable().renderingMode(.template).scaledToFit().frame(width: 48, height: 48)
                                .foregroundStyle(SheetInk2.secondary)
                                .frame(maxWidth: .infinity, maxHeight: .infinity)
                                .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SheetField.fill))
                                .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SheetField.edge, lineWidth: 1))
                        }
                    }
                    .frame(width: 148, height: 148).padding(.top, 20)
                    // The placeholder in the field's font, #9AA3AE dark / #4F5A67 light.
                    TextField("", text: $name, prompt: Text("Playlist name").foregroundStyle(NewPlaylistInk.placeholder))
                        .font(.title3.weight(.semibold)).multilineTextAlignment(.center)
                        .accessibilityIdentifier("Playlist name")
                        .focused($focused).submitLabel(.done).onSubmit { if ok { create() } }
                        .tint(SheetField.caret)
                        .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
                        // White 8% / ink 5.6%, so the placeholder keeps 5:1.
                        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(SheetField.fill))
                        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(SheetField.edge, lineWidth: 1))
                        .padding(.horizontal, 16).padding(.top, 20)
                    if let seed {
                        Text("Starts with \(seed.title)").font(.footnote).foregroundStyle(SheetInk2.secondary).lineLimit(1).padding(.top, 10).padding(.horizontal, 16)
                    }
                }
                .frame(maxWidth: .infinity)
            }
            .scrollBounceBehavior(.basedOnSize)
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .onAppear { focused = true }
    }

    private func create() {
        let n = name.trimmingCharacters(in: .whitespaces)
        saving = true
        Task {
            let p = await app.playlists.create(name: n, tracks: seed.map { [$0] } ?? [])
            saving = false
            guard let p else { return }
            dismiss()
            // Made from the Playlists tab: open it, ready for music.
            if seed == nil { app.nav.path.append(.userPlaylist(p.id)) }
        }
    }
}
