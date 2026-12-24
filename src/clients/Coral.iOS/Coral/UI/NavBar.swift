import SwiftUI


/// Plain-text nav buttons ("‹ Settings", "Reset"). iOS 26 draws toolbar buttons as glass capsules.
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
                            Text(title).font(.body)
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

/// Sign out / Sign out all / Remove all: a bottom action sheet. The page dims (ground .55), then one card with
/// the message and the destructive action, and a separate Cancel card, 8pt from the screen edges. iOS 26 shows
/// `confirmationDialog` as a popover instead, so this draws its own.
extension View {
    func bottomActionSheet(isPresented: Binding<Bool>, title: String? = nil, message: String, action: String, perform: @escaping () -> Void) -> some View {
        fullScreenCover(isPresented: isPresented) {
            BottomActionSheet(title: title, message: message, action: action, perform: perform, isPresented: isPresented)
        }
        .transaction { $0.disablesAnimations = true }
    }
}

private struct BottomActionSheet: View {
    let title: String?
    let message: String
    let action: String
    let perform: () -> Void
    @Binding var isPresented: Bool
    @State private var shown = false

    var body: some View {
        ZStack(alignment: .bottom) {
            SheetInk.dim.opacity(shown ? 1 : 0).ignoresSafeArea()
                .onTapGesture { dismiss() }
                .accessibilityHidden(true)
            if shown {
                VStack(spacing: 8) {
                    VStack(spacing: 0) {
                        VStack(spacing: 4) {
                            if let title { Text(title).font(.headline).foregroundStyle(Theme.fg).accessibilityAddTraits(.isHeader) }
                            Text(message).font(.subheadline).lineSpacing(2).foregroundStyle(SheetInk.message)
                        }
                            .multilineTextAlignment(.center)
                            .padding(.horizontal, 20).padding(.vertical, 16).frame(maxWidth: .infinity)
                            .overlay(alignment: .bottom) { SheetInk.hairline.frame(height: 0.5) }
                        Button { dismiss(); perform() } label: {
                            Text(action).font(.title3).foregroundStyle(SheetInk.destructive)
                                .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 56).contentShape(Rectangle())
                        }
                        .buttonStyle(RowStyle())
                        // The confirm can share its label with the row that opened it (Remove all downloads).
                        .accessibilityIdentifier("sheet-action")
                    }
                    .background(.ultraThinMaterial)
                    .background(SheetInk.card)
                    .clipShape(RoundedRectangle(cornerRadius: 24, style: .continuous))
                    Button { dismiss() } label: {
                        Text("Cancel").font(.title3.weight(.semibold)).foregroundStyle(Theme.fg)
                            .frame(maxWidth: .infinity).padding(.vertical, 6).frame(minHeight: 56)
                            .background(RoundedRectangle(cornerRadius: 24, style: .continuous).fill(SheetInk.cancel))
                    }
                    .buttonStyle(PressStyle())
                }
                .padding(.horizontal, 8).padding(.bottom, 8)
                // 8pt from the screen's bottom edge, under the home indicator like the system sheet.
                .ignoresSafeArea(edges: .bottom)
                .transition(.move(edge: .bottom))
            }
        }
        .presentationBackground(.clear)
        .onAppear { withAnimation(Theme.ease) { shown = true } }
    }

    private func dismiss() {
        withAnimation(Theme.ease) { shown = false }
        Task { try? await Task.sleep(for: .milliseconds(250)); isPresented = false }
    }
}

/// "MacBook Pro, Firefox and iPad": no comma before "and".
func joinedList(_ names: [String]) -> String {
    guard names.count > 1 else { return names.first ?? "" }
    return names.dropLast().joined(separator: ", ") + " and " + names.last!
}

/// The action sheet's colours. The light-mode ones follow
/// the system action sheet (a near-white card, ink text, a darker red).
private enum SheetInk {
    static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    // Light: #FAFBFC at 92% and 95%, #4F5A67, the action in #7C403C.
    static let card = dyn(UIColor(hex: 0xFAFBFC, alpha: 0.92), UIColor(hex: 0x262C34, alpha: 0.9))
    static let cancel = dyn(UIColor(hex: 0xFAFBFC, alpha: 0.95), UIColor(hex: 0x30363E, alpha: 0.95))
    static let message = dyn(UIColor(hex: 0x4F5A67), UIColor(hex: 0xC9D0D8))
    static let destructive = dyn(UIColor(hex: 0x7C403C), UIColor(hex: 0xFF8A80))
    /// The page behind: #040609 at 55% on dark, #111821 at 25% on light.
    static let dim = dyn(UIColor(hex: 0x111821, alpha: 0.25), UIColor(hex: 0x040609, alpha: 0.55))
    static let hairline = dyn(UIColor(hex: 0x111821, alpha: 0.12), .white.withAlphaComponent(0.16))
}
