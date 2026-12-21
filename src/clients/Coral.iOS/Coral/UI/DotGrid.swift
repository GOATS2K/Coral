import OSLog
import QuartzCore
import SwiftUI
import UIKit

extension EnvironmentValues {
    /// Set while something covers this view but keeps it in the window (Now playing over the tabs, the Queue and
    /// the Equaliser over Now playing), so its dot grid stops breathing.
    @Entry var dotGridPaused = false
    /// A fixed breath for every dot grid below, for shots of whole screens (a Wash) so two runs give the same pixels.
    @Entry var dotGridPhase: Double? = nil
}

/// The breathing's timing, as a plain function of the wall clock so every copy stays in step.
enum DotGridPhase {
    /// One breath: 30 s out, 30 s back.
    static let period: TimeInterval = 60
    static let half: TimeInterval = 30
    /// The lattice grows from 20pt to 23pt.
    static let maxScale: CGFloat = 23.0 / 20
    static let maxOpacity: Float = 0.85
    static let minOpacity: Float = 0.30

    /// Seconds into the current breath, 0..<60.
    static func elapsed(at date: Date) -> TimeInterval {
        let t = date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: period)
        return t < 0 ? t + period : t
    }

    /// How far the grid has breathed out: 0 at 20pt, 1 at 23pt.
    static func progress(at date: Date) -> Double {
        let t = elapsed(at: date)
        return t < half ? t / half : 2 - t / half
    }

    /// The breath to hold still, or nil to breathe. Reduce Motion holds the grid at rest (20pt, .85).
    static func held(phase: Double?, reduceMotion: Bool) -> Double? {
        phase ?? (reduceMotion ? 0 : nil)
    }

    static func scale(_ p: Double) -> CGFloat { 1 + (maxScale - 1) * p }
    static func opacity(_ p: Double) -> Float { maxOpacity - (maxOpacity - minOpacity) * Float(p) }
}

/// Starlight Dynamics dot grid: two offset 20pt lattices that slowly breathe (30s, alternating).
/// The dots are drawn once as a tile; Core Animation scales and fades the layer. A copy out of the window
/// (a page under another, an inactive tab) or paused stops animating. With Reduce Motion on, it rests still.
struct DotGrid: View {
    var paused = false
    /// A fixed breath (0…1) for previews and shots, so they do not move.
    var phase: Double? = nil
    /// Previews and shots set Reduce Motion here; nil follows the system setting.
    var reduceMotion: Bool? = nil
    @Environment(\.dotGridPaused) private var covered
    @Environment(\.dotGridPhase) private var shotPhase
    @Environment(\.accessibilityReduceMotion) private var systemReduceMotion

    var body: some View {
        DotGridRepresentable(paused: paused || covered,
                             phase: DotGridPhase.held(phase: phase ?? shotPhase, reduceMotion: reduceMotion ?? systemReduceMotion))
            .ignoresSafeArea()
            .allowsHitTesting(false)
            .accessibilityHidden(true)
    }
}

private struct DotGridRepresentable: UIViewRepresentable {
    let paused: Bool
    let phase: Double?

    func makeUIView(context: Context) -> DotGridView { DotGridView() }

    func updateUIView(_ view: DotGridView, context: Context) {
        view.set(paused: paused, phase: phase)
    }
}

final class DotGridView: UIView {
    private let grid = CALayer()
    private var paused = false
    private var phase: Double?
    private var breathing = false
    private static let breathKey = "breath"
    /// How many copies breathe now, logged when it changes (a check that covered copies stop).
    private static var breathingCount = 0
    private static let log = Logger(subsystem: "app.coral.ios", category: "dotgrid")

    override init(frame: CGRect) {
        super.init(frame: frame)
        isUserInteractionEnabled = false
        backgroundColor = .clear
        clipsToBounds = true
        grid.anchorPoint = .zero
        layer.addSublayer(grid)
        drawTile()
        registerForTraitChanges([UITraitUserInterfaceStyle.self, UITraitDisplayScale.self]) { (view: DotGridView, _) in
            view.drawTile()
        }
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) { fatalError("init(coder:) is not used") }

    func set(paused: Bool, phase: Double?) {
        guard paused != self.paused || phase != self.phase else { return }
        self.paused = paused
        self.phase = phase
        update()
    }

    override func layoutSubviews() {
        super.layoutSubviews()
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        grid.bounds = CGRect(origin: .zero, size: bounds.size)
        grid.position = .zero
        CATransaction.commit()
    }

    override func didMoveToWindow() {
        super.didMoveToWindow()
        update()
    }

    /// One 20pt cell: a dot1 dot on the corners (four quarters that meet across tiles) and a dot2 dot in the middle.
    private func drawTile() {
        let traits = traitCollection
        let format = UIGraphicsImageRendererFormat(for: traits)
        let tile = UIGraphicsImageRenderer(size: CGSize(width: 20, height: 20), format: format).image { ctx in
            let c = ctx.cgContext
            c.setFillColor(UIColor(Theme.dot1).resolvedColor(with: traits).cgColor)
            for p in [CGPoint(x: 0, y: 0), CGPoint(x: 20, y: 0), CGPoint(x: 0, y: 20), CGPoint(x: 20, y: 20)] {
                c.fillEllipse(in: CGRect(x: p.x - 0.5, y: p.y - 0.5, width: 1, height: 1))
            }
            c.setFillColor(UIColor(Theme.dot2).resolvedColor(with: traits).cgColor)
            c.fillEllipse(in: CGRect(x: 9.5, y: 9.5, width: 1, height: 1))
        }
        grid.backgroundColor = UIColor(patternImage: tile).cgColor
    }

    /// Runs the breath at the wall clock's phase, or holds still at it.
    private func update() {
        CATransaction.begin()
        CATransaction.setDisableActions(true)
        grid.removeAnimation(forKey: Self.breathKey)
        let p = phase ?? DotGridPhase.progress(at: Date())
        grid.transform = CATransform3DMakeScale(DotGridPhase.scale(p), DotGridPhase.scale(p), 1)
        grid.opacity = DotGridPhase.opacity(p)
        if window != nil, !paused, phase == nil {
            let scale = CABasicAnimation(keyPath: "transform.scale")
            scale.fromValue = 1
            scale.toValue = DotGridPhase.maxScale
            let fade = CABasicAnimation(keyPath: "opacity")
            fade.fromValue = DotGridPhase.maxOpacity
            fade.toValue = DotGridPhase.minOpacity
            scale.duration = DotGridPhase.half
            fade.duration = DotGridPhase.half
            let breath = CAAnimationGroup()
            breath.animations = [scale, fade]
            breath.duration = DotGridPhase.half
            breath.autoreverses = true
            breath.repeatCount = .infinity
            breath.timingFunction = CAMediaTimingFunction(name: .linear)
            breath.isRemovedOnCompletion = false
            // Start the breath where the wall clock is, so every copy breathes together.
            breath.beginTime = grid.convertTime(CACurrentMediaTime(), from: nil) - DotGridPhase.elapsed(at: Date())
            breath.fillMode = .both
            grid.add(breath, forKey: Self.breathKey)
        }
        CATransaction.commit()
        let now = grid.animation(forKey: Self.breathKey) != nil
        if now != breathing {
            breathing = now
            Self.breathingCount += now ? 1 : -1
            Self.log.debug("dot grids breathing: \(Self.breathingCount)")
        }
    }
}

#Preview("Dot grid, dark") {
    ZStack { Theme.ground; DotGrid(phase: 0) }.ignoresSafeArea().preferredColorScheme(.dark)
}

#Preview("Dot grid, light") {
    ZStack { Theme.ground; DotGrid(phase: 0) }.ignoresSafeArea().preferredColorScheme(.light)
}

#Preview("Dot grid, breathing") {
    ZStack { Theme.ground; DotGrid() }.ignoresSafeArea()
}

#Preview("Dot grid, Reduce Motion") {
    ZStack { Theme.ground; DotGrid(reduceMotion: true) }.ignoresSafeArea()
}
