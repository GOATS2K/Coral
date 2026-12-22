import AVFoundation
import AVKit
import SwiftUI

/// Moves Now playing down by the pull, reading it in a modifier of its own so a drag frame doesn't redraw the page.
struct PullOffset: ViewModifier {
    let scroll: SheetScroll
    func body(content: Content) -> some View { content.offset(y: scroll.pull).opacity(scroll.fade) }
}

/// Pull down to close, as a UIKit pan on the scroll view it sits in, working alongside the scroll view's own pan.
/// It starts only on a downward drag with the scroll view at the top, measures in the window (the player it moves
/// would shift its own coordinates), and always reports the end, cancelled touches too, which a SwiftUI drag over a
/// scroll view does not. The scroll view doesn't bounce, so the page moves as one.
struct PullToClose: UIViewRepresentable {
    let moved: (CGFloat) -> Void
    /// Translation and velocity down, in points and points per second.
    let ended: (CGFloat, CGFloat) -> Void

    func makeCoordinator() -> Pan { Pan() }
    func makeUIView(context: Context) -> UIView {
        let v = Finder()
        v.pan = context.coordinator
        return v
    }
    func updateUIView(_ uiView: UIView, context: Context) {
        context.coordinator.moved = moved
        context.coordinator.ended = ended
    }

    final class Pan: NSObject, UIGestureRecognizerDelegate {
        var moved: (CGFloat) -> Void = { _ in }
        var ended: (CGFloat, CGFloat) -> Void = { _, _ in }
        weak var scroll: UIScrollView?
        lazy var recognizer: UIPanGestureRecognizer = {
            let r = UIPanGestureRecognizer(target: self, action: #selector(pan(_:)))
            r.delegate = self
            return r
        }()

        @objc func pan(_ r: UIPanGestureRecognizer) {
            let t = max(0, r.translation(in: nil).y)
            switch r.state {
            case .changed: moved(t)
            case .ended: ended(t, r.velocity(in: nil).y)
            case .cancelled, .failed: ended(t, 0)
            default: break
            }
        }

        func gestureRecognizerShouldBegin(_ g: UIGestureRecognizer) -> Bool {
            guard let scroll, let r = g as? UIPanGestureRecognizer else { return false }
            let v = r.velocity(in: nil)
            // At the top, give or take 4pt: after opening, the list rests 1.3pt under it (seen on an iPhone 15 Pro
            // Max), and a strict test made every first swipe only scroll that last bit. The pull then pins it there.
            let top = -scroll.adjustedContentInset.top
            guard scroll.contentOffset.y <= top + 4, v.y > abs(v.x) else { return false }
            scroll.contentOffset.y = top
            return true
        }

        func gestureRecognizer(_ g: UIGestureRecognizer, shouldRecognizeSimultaneouslyWith other: UIGestureRecognizer) -> Bool { true }
    }

    private final class Finder: UIView {
        weak var pan: Pan?
        override func didMoveToWindow() {
            super.didMoveToWindow()
            var v = superview
            while let s = v, !(s is UIScrollView) { v = s.superview }
            guard let scroll = v as? UIScrollView, let pan, pan.scroll !== scroll else { return }
            scroll.bounces = false
            pan.scroll = scroll
            scroll.addGestureRecognizer(pan.recognizer)
        }
    }
}
