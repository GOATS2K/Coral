import AVFoundation
import AVKit
import SwiftUI

/// One line of text that scrolls when it doesn't fit: after 2.5 s it moves left at 30pt/s until a second copy, 40pt
/// behind, has taken its place, then waits again. The right edge fades over 12pt while it can scroll, the left one
/// only while it moves. The scroll is one
/// linear animation per round, so Core Animation moves it; the loop is the view's task and ends with the view.
/// Reduce Motion: no scroll, the line ends in "…".
struct Marquee<Label: View>: View {
    let text: String
    @ViewBuilder let label: (String) -> Label
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    /// Off screen (Coral in the background) it stops: nobody sees it.
    @Environment(\.scenePhase) private var phase
    @State private var textWidth: CGFloat = 0
    @State private var boxWidth: CGFloat = 0
    @State private var shift: CGFloat = 0

    private static var gap: CGFloat { 40 }
    private var scrolls: Bool { !reduceMotion && textWidth > boxWidth + 1 && boxWidth > 0 }

    var body: some View {
        // The box takes the line's height and the width it is given; the text is measured at its full width.
        label(text).lineLimit(1).hidden()
            .frame(maxWidth: .infinity, alignment: .leading)
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { boxWidth = $0 }
            .overlay(alignment: .leading) {
                if scrolls {
                    HStack(spacing: Self.gap) { label(text).fixedSize(); label(text).fixedSize() }
                        .offset(x: shift)
                        .frame(width: boxWidth, alignment: .leading)
                        .clipped()
                        // The left edge fades only while the line moves: at rest the title starts sharp.
                        .mask(LinearGradient(stops: [.init(color: shift < 0 ? .clear : .black, location: 0),
                                                     .init(color: .black, location: 12 / max(boxWidth, 1)),
                                                     .init(color: .black, location: 1 - 12 / max(boxWidth, 1)), .init(color: .clear, location: 1)],
                                             startPoint: .leading, endPoint: .trailing))
                } else {
                    label(text).lineLimit(1)
                }
            }
            .background(alignment: .leading) {
                label(text).fixedSize().hidden()
                    .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { textWidth = $0 }
            }
            // Read as plain text (VoiceOver, and UI tests that find the title as static text).
            .accessibilityElement().accessibilityLabel(text).accessibilityAddTraits(.isStaticText)
            .task(id: "\(text)|\(scrolls)|\(phase == .active)") {
                shift = 0
                guard scrolls, phase == .active else { return }
                let distance = textWidth + Self.gap
                while !Task.isCancelled {
                    try? await Task.sleep(for: .seconds(2.5))
                    guard !Task.isCancelled else { return }
                    withAnimation(.linear(duration: distance / 30)) { shift = -distance }
                    try? await Task.sleep(for: .seconds(distance / 30))
                    guard !Task.isCancelled else { return }
                    // The second copy now sits where the first began: jump back without a frame's difference.
                    var t = Transaction(); t.disablesAnimations = true
                    withTransaction(t) { shift = 0 }
                }
            }
    }
}
