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

/// R20SessionsSignOutAll / R21RemoveAll: a bottom action sheet. The page dims (ground .55), then one card with
/// the message and the destructive action, and a separate Cancel card, 8pt from the screen edges. iOS 26 shows
/// `confirmationDialog` as a popover instead, so this draws its own.
extension View {
    func bottomActionSheet(isPresented: Binding<Bool>, message: String, action: String, perform: @escaping () -> Void) -> some View {
        fullScreenCover(isPresented: isPresented) {
            BottomActionSheet(message: message, action: action, perform: perform, isPresented: isPresented)
        }
        .transaction { $0.disablesAnimations = true }
    }
}

private struct BottomActionSheet: View {
    let message: String
    let action: String
    let perform: () -> Void
    @Binding var isPresented: Bool
    @State private var shown = false

    var body: some View {
        ZStack(alignment: .bottom) {
            Color(UIColor(hex: 0x040609)).opacity(shown ? 0.55 : 0).ignoresSafeArea()
                .onTapGesture { dismiss() }
                .accessibilityHidden(true)
            if shown {
                VStack(spacing: 8) {
                    VStack(spacing: 0) {
                        Text(message).font(.system(size: 15)).lineSpacing(5).multilineTextAlignment(.center)
                            .foregroundStyle(Color(UIColor(hex: 0xC9D0D8)))
                            .padding(.horizontal, 20).padding(.vertical, 16).frame(maxWidth: .infinity)
                            .overlay(alignment: .bottom) { Color.white.opacity(0.16).frame(height: 0.5) }
                        Button { dismiss(); perform() } label: {
                            Text(action).font(.system(size: 20)).foregroundStyle(Color(UIColor(hex: 0xFF8A80)))
                                .frame(maxWidth: .infinity).frame(height: 56).contentShape(Rectangle())
                        }
                        .buttonStyle(RowStyle())
                    }
                    .background(.ultraThinMaterial)
                    .background(Color(UIColor(hex: 0x262C34)).opacity(0.9))
                    .clipShape(RoundedRectangle(cornerRadius: 24, style: .continuous))
                    Button { dismiss() } label: {
                        Text("Cancel").font(.system(size: 20, weight: .semibold)).foregroundStyle(Color(UIColor(hex: 0xEEF2F6)))
                            .frame(maxWidth: .infinity).frame(height: 56)
                            .background(RoundedRectangle(cornerRadius: 24, style: .continuous).fill(Color(UIColor(hex: 0x30363E)).opacity(0.95)))
                    }
                    .buttonStyle(PressStyle())
                }
                .padding(.horizontal, 8).padding(.bottom, 8)
                .transition(.move(edge: .bottom))
            }
        }
        .presentationBackground(.clear)
        .environment(\.colorScheme, .dark)
        .onAppear { withAnimation(Theme.ease) { shown = true } }
    }

    private func dismiss() {
        withAnimation(Theme.ease) { shown = false }
        Task { try? await Task.sleep(for: .milliseconds(250)); isPresented = false }
    }
}

/// "MacBook Pro, Firefox and iPad": the boards' lists have no comma before "and".
func joinedList(_ names: [String]) -> String {
    guard names.count > 1 else { return names.first ?? "" }
    return names.dropLast().joined(separator: ", ") + " and " + names.last!
}
