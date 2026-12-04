import SwiftUI


/// The canvas's plain-text nav buttons ("‹ Settings", "Reset"): iOS 26 draws toolbar buttons as glass capsules,
/// the boards don't.
extension View {
    /// Replaces the system back button with "‹ title" in plain text. Swipe-back keeps working: CoralApp.swift's
    /// UINavigationController extension re-enables the edge swipe for every stack.
    func plainBack(_ title: String, action: (() -> Void)? = nil) -> some View {
        modifier(PlainBack(title: title, action: action))
    }
}

private struct PlainBack: ViewModifier {
    let title: String
    let action: (() -> Void)?
    @Environment(\.dismiss) private var dismiss
    func body(content: Content) -> some View {
        content
            .navigationBarBackButtonHidden()
            .toolbar {
                ToolbarItem(placement: .topBarLeading) {
                    Button { if let action { action() } else { dismiss() } } label: {
                        HStack(spacing: 5) {
                            Image(systemName: "chevron.left").font(.system(size: 20, weight: .medium))
                            Text(title).font(.system(size: 17))
                        }
                        .foregroundStyle(Theme.fg)
                    }
                    .accessibilityLabel(title)
                }
                .sharedBackgroundVisibility(.hidden)
            }
    }
}

/// A plain-text trailing toolbar button ("Reset", "Done").
struct PlainToolbarButton: ToolbarContent {
    let title: String
    var weight: Font.Weight = .regular
    let action: () -> Void
    var body: some ToolbarContent {
        ToolbarItem(placement: .topBarTrailing) {
            Button(action: action) { Text(title).font(.system(size: 17, weight: weight)).foregroundStyle(Theme.fg) }
        }
        .sharedBackgroundVisibility(.hidden)
    }
}
