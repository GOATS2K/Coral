import SwiftUI

/// Cancel, Add folder, Add; the path field and what it's for.
struct AddFolderSheet: View {
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Binding var path: String
    let error: String?
    let add: (String) async -> Bool
    @State private var saving = false
    /// The path the server refused.
    @State private var failed: String?
    @FocusState private var focused: Bool

    var body: some View {
        let ok = !path.trimmingCharacters(in: .whitespaces).isEmpty && !saving
        VStack(alignment: .leading, spacing: 0) {
            SheetBar(title: "Add folder", margin: 0) {
                Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg)
            } trailing: {
                Button("Add") { submit() }.font(.headline).foregroundStyle(ok ? SheetInk2.create : NewPlaylistInk.disabled).disabled(!ok)
            }
            // As New playlist: the buttons stay and the rest scrolls.
            ScrollView {
                VStack(alignment: .leading, spacing: 0) {
                    // The placeholder shows the answer's shape, in the New playlist placeholder colours.
                    TextField("", text: $path, prompt: Text("/path/to/music").foregroundStyle(NewPlaylistInk.placeholder))
                        .accessibilityLabel("Folder on the server")
                        .font(.body).autocorrectionDisabled().textInputAutocapitalization(.never)
                        .focused($focused).submitLabel(.done).onSubmit { if ok { submit() } }
                        .tint(FolderField.caret)
                        .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
                        .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(FolderField.fill))
                        // A failed path: a 1.5pt edge in the error colour.
                        .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous)
                            .strokeBorder(failed == nil ? FolderField.edge : FolderField.error, lineWidth: failed == nil ? 1 : 1.5))
                        .padding(.top, 20)
                    Text(failed.map { "Coral can’t find \($0) on the server. Check the path and that the server can read it." } ?? "The folder’s path on the server")
                        .font(.footnote).foregroundStyle(failed == nil ? SheetInk2.secondary : FolderField.error)
                        .fixedSize(horizontal: false, vertical: true)
                        .padding(.horizontal, 16).padding(.top, 8)
                }
            }
            .scrollBounceBehavior(.basedOnSize)
        }
        .padding(.horizontal, 16)
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .onAppear { focused = true }
    }

    private func submit() {
        saving = true
        let tried = path.trimmingCharacters(in: .whitespaces)
        Task {
            if await add(path) { dismiss() } else { failed = tried }
            saving = false
        }
    }
}

/// The New playlist field's fill and edge; the error in #FF8A80 / #A3352E.
private enum FolderField {
    static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let fill = SheetField.fill
    static let edge = SheetField.edge
    static let error = dyn(UIColor(hex: 0xA3352E), UIColor(hex: 0xFF8A80))
    static let caret = SheetField.caret
}
