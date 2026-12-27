import AVFoundation
import AVKit
import SwiftUI

/// Swipe the cover sideways to change track. The covers sit in a row a screen width apart: the playing one, and the
/// tracks before and after it off-screen on either side. The row follows the finger; let go far (60pt) or fast
/// enough and the neighbour slides into place and plays, else the row springs back. With no track that way it only
/// gives a little. Right to left is the next track, left to right the one before. A drag that starts mostly downward
/// is left to the pull to close. Each cover is keyed by its queue item, so the one that slid in stays put as it
/// becomes the playing one. The offset lives here, so a drag frame redraws only the covers.
struct CoverSwipe: View {
    struct Slot: Equatable { let id: String; let url: URL? }
    let width: CGFloat
    let current: Slot?
    let previous: Slot?
    let next: Slot?
    let paused: Bool
    let shadow: Color
    let crossfade: Double
    let goNext: () -> Void
    let goPrevious: () -> Void
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private struct Drag { var dx: CGFloat = 0; var sideways: Bool? }
    /// Resets on its own when the drag ends or iOS cancels it (the scroll view took the touch).
    @GestureState private var drag = Drag()
    /// Where the row rests after a release: springing back, or sliding the neighbour in.
    @State private var slide: CGFloat = 0

    private var side: CGFloat { width - 48 }
    /// The row is moving (a drag or its release): no fade on a track change then.
    private var moving: Bool { drag.dx != 0 || slide != 0 }

    var body: some View {
        let shift = slide + give(drag.dx)
        ZStack {
            ForEach(slots(shift), id: \.slot.id) { place, slot in
                Cover(url: slot.url, radius: 14, crossfade: place == 0 ? crossfade : nil)
                    .frame(width: side, height: side)
                    .scaleEffect(place == 0 && paused ? 0.94 : 1)
                    .animation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.6), value: paused)
                    .shadow(color: shadow, radius: 26, y: 14)
                    .offset(x: CGFloat(place) * width + shift)
                    .transition(.opacity)
            }
        }
        .frame(width: width, height: side)
        // A track change from elsewhere (a button, the lock screen): the new cover fades in over the old one.
        .animation(moving ? nil : .easeOut(duration: crossfade), value: current?.id)
        .contentShape(Rectangle())
        .simultaneousGesture(DragGesture(minimumDistance: 12)
            .updating($drag) { v, d, _ in
                if d.sideways == nil { d.sideways = abs(v.translation.width) > abs(v.translation.height) }
                d.dx = d.sideways == true ? v.translation.width : 0
            }
            .onEnded { v in
                let dx = v.translation.width
                guard abs(dx) > abs(v.translation.height) else { return }
                // Picks up where the finger let go: the drag resets to 0 in the same update.
                slide = give(dx)
                let target = dx < 0 ? next : previous
                guard target != nil, abs(dx) > 60 || abs(v.predictedEndTranslation.width) > 160 else {
                    return withAnimation(.spring(duration: 0.3)) { slide = 0 }
                }
                let go = dx < 0 ? goNext : goPrevious
                if reduceMotion { slide = 0; return go() }
                withAnimation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.3)) { slide = dx < 0 ? -width : width } completion: {
                    // The neighbour is now in the middle: it becomes the playing cover where it is.
                    var t = Transaction()
                    t.disablesAnimations = true
                    withTransaction(t) { go(); slide = 0 }
                }
            })
    }

    /// The covers to draw with their place in the row (-1, 0, 1): the playing one, and the neighbour on the side the
    /// row is moving towards (with two tracks on Repeat All both neighbours are the same item).
    private func slots(_ shift: CGFloat) -> [(place: Int, slot: Slot)] {
        var r: [(Int, Slot)] = []
        if let current { r.append((0, current)) }
        if shift > 0, let previous, previous.id != current?.id { r.append((-1, previous)) }
        if shift < 0, let next, next.id != current?.id { r.append((1, next)) }
        return r
    }

    /// Past the last track (or before the first) the row only gives a little.
    private func give(_ dx: CGFloat) -> CGFloat {
        if dx < 0, next == nil { return dx * 0.25 }
        if dx > 0, previous == nil { return dx * 0.25 }
        return dx
    }
}
