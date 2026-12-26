import SwiftUI

// Larger Text: at the accessibility sizes, things beside each other go under each other, text wraps, and what is higher
// than the screen scrolls. docs/design/ios/README.md, "Larger Text".

/// A title and what stands at the row's right edge; under the title at the accessibility sizes.
struct LargeTextRow<Leading: View, Trailing: View>: View {
    @Environment(\.dynamicTypeSize) private var size
    var spacing: CGFloat = 8
    @ViewBuilder let leading: Leading
    @ViewBuilder let trailing: Trailing

    var body: some View {
        if size.isAccessibilitySize {
            VStack(alignment: .leading, spacing: 2) { leading; trailing }
                .multilineTextAlignment(.leading).frame(maxWidth: .infinity, alignment: .leading)
        } else {
            HStack(spacing: spacing) { leading; Spacer(minLength: 8); trailing }
        }
    }
}

/// A row that becomes a column at the accessibility sizes.
struct LargeTextStack<Content: View>: View {
    @Environment(\.dynamicTypeSize) private var size
    var spacing: CGFloat = 8
    /// Set by a page that picks by the room it has.
    var stacked: Bool?
    @ViewBuilder let content: Content

    var body: some View {
        let layout = stacked ?? size.isAccessibilitySize ? AnyLayout(VStackLayout(alignment: .leading, spacing: 8)) : AnyLayout(HStackLayout(spacing: spacing))
        layout { content }
    }
}

private struct OneLine: ViewModifier {
    @Environment(\.dynamicTypeSize) private var size
    func body(content: Content) -> some View { content.lineLimit(size.isAccessibilitySize ? nil : 1) }
}

extension View {
    /// One line; at the accessibility sizes as many as it needs.
    func oneLine() -> some View { modifier(OneLine()) }
}

/// Scrolls only when its content is higher than the room it gets, and is never higher than its content, so a tap below
/// it reaches the page.
struct FittedScroll<Content: View>: View {
    @ViewBuilder let content: Content
    @State private var height = CGFloat.infinity

    var body: some View {
        ScrollView { content.onGeometryChange(for: CGFloat.self) { $0.size.height } action: { height = $0 } }
            .scrollBounceBehavior(.basedOnSize)
            .frame(maxHeight: height)
    }
}

/// A sheet as high as its content; iOS limits it to the screen, and then the content scrolls. `bottom` stays in view.
struct FittedSheet<Content: View, Bottom: View>: View {
    /// The height it opens with, before the content is measured.
    let opening: CGFloat
    /// Lower content is centred in this height.
    var minimum: CGFloat = 0
    @ViewBuilder let content: Content
    @ViewBuilder let bottom: Bottom
    @State private var contentHeight: CGFloat?
    @State private var bottomHeight: CGFloat = 0

    var body: some View {
        VStack(spacing: 0) {
            ScrollView { content.onGeometryChange(for: CGFloat.self) { $0.size.height } action: { contentHeight = $0 } }
                .scrollBounceBehavior(.basedOnSize)
                .frame(maxHeight: contentHeight)
            bottom.onGeometryChange(for: CGFloat.self) { $0.size.height } action: { bottomHeight = $0 }
        }
        .presentationDetents([.height(contentHeight.map { max(minimum, $0 + bottomHeight) } ?? opening)])
        .presentationDragIndicator(.visible)
    }
}
