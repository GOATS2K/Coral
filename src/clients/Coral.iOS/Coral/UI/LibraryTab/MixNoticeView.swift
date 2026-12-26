import SwiftUI

/// Tracks taken off Mixes. `more` are the album's other long tracks still on the list (a podcast's episodes).
struct MixNotice: Identifiable, Equatable {
    let id = UUID()
    let removed: [String]
    var more: [String] = []
}

/// "Removed from Mixes", still in the library, with Undo; under it, the album's other mixes in one tap.
/// Gone after four seconds, or eight when it offers more.
struct MixNoticeView: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent

    var body: some View {
        if let n = app.facets.notice {
            VStack(alignment: .leading, spacing: 0) {
                HStack(spacing: 12) {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(title(n)).font(.subheadline.weight(.semibold))
                        Text("Still in your library.").font(.footnote).foregroundStyle(Theme.accessoryDim)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    button("Undo") { app.facets.undo(n) }
                }
                .padding(.leading, 16).padding(.trailing, 4).padding(.vertical, 8)
                if !n.more.isEmpty {
                    Hairline()
                    button("Remove \(n.more.count) more from this album") { app.facets.removeMore(n) }
                        .frame(maxWidth: .infinity, alignment: .leading).padding(.horizontal, 4)
                }
            }
            .background(LgGlass(shape: RoundedRectangle(cornerRadius: 20, style: .continuous)))
            .padding(.horizontal, 16)
            .transition(.move(edge: .bottom).combined(with: .opacity))
            .task(id: n.id) {
                UIAccessibility.post(notification: .announcement, argument: "\(title(n)). Still in your library.")
                try? await Task.sleep(for: .seconds(n.more.isEmpty ? 4 : 8))
                if app.facets.notice?.id == n.id { app.facets.notice = nil }
            }
        }
    }

    private func title(_ n: MixNotice) -> String {
        n.removed.count == 1 ? "Removed from Mixes" : "\(n.removed.count) tracks removed from Mixes"
    }

    private func button(_ title: String, action: @escaping () -> Void) -> some View {
        Button { withAnimation(Theme.ease) { action() } } label: {
            Text(title).font(.subheadline).foregroundStyle(accent.litText)
                .padding(.horizontal, 12).frame(minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(.plain)
    }
}
