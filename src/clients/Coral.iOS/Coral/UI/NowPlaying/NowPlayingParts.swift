import AVFoundation
import AVKit
import SwiftUI

/// The 44pt control in a dark frosted circle, readable over any cover (.55 fill for 3:1 contrast over white).
struct OverArtIcon: View {
    let symbol: String
    var body: some View {
        Image(systemName: symbol).font(.system(size: 19, weight: .medium))
            .foregroundStyle(Theme.onArt)
            .frame(width: 44, height: 44)
            .background { Circle().overArtFill() }
    }
}

extension Shape {
    /// The dark see-through backing of a control over cover art.
    func overArtFill() -> some View {
        fill(.ultraThinMaterial).overlay(fill(Color(red: 10 / 255, green: 12 / 255, blue: 16 / 255).opacity(0.55)))
            .environment(\.colorScheme, .dark)
    }
}

/// The panel's glass: a light blur with a faint tint, no edge or sheen (rgba(15,19,24,.14) dark,
/// rgba(255,255,255,.22) light).
struct PanelGlass: View {
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        Rectangle().fill(.ultraThinMaterial)
            .overlay(scheme == .light ? Color.white.opacity(0.22) : Color(UIColor(hex: 0x0F1318)).opacity(0.14))
    }
}

enum MoreLikeThisTap {
    /// The wash, blur and accent settle over 600 ms, cubic-bezier(.2,.8,.2,1).
    static let settle = Animation.timingCurve(0.2, 0.8, 0.2, 1, duration: 0.6)
}

/// Ease-in-out (smoothstep) of x, clamped to 0…1.
enum Fade {
    static func curve(_ x: Double) -> Double { let x = min(1, max(0, x)); return x * x * (3 - 2 * x) }
}

/// The title and artist a SwapFade shows.
struct Swap: Equatable {
    let id: String?
    let title: String
    /// The artist, and in a mix the mix.
    let line: String
    /// The full player's title and the line under it.
    let heading: String
    let detail: String
    let headingUnknown: Bool
    let maybe: Bool
    let unknown: Bool
    let confirms: String?

    init(_ s: NowShowing?) {
        id = s?.id; title = s?.title ?? ""; line = s?.line ?? ""; heading = s?.heading ?? ""
        detail = s?.detail ?? ""; headingUnknown = s?.headingUnknown ?? false
        maybe = s?.maybe ?? false; unknown = s?.unknown ?? false; confirms = s?.confirms
    }
}

/// Before the artist when Coral isn't sure of a mix's tune.
struct MaybePill: View {
    /// A tap confirms the tune: "Maybe?".
    var confirm: (() -> Void)?
    /// "Maybe · 3 matches", where the menu has Choose track.
    var matches = 1

    var body: some View {
        if let confirm {
            Button(action: confirm) { pill.padding(.vertical, 14).contentShape(Rectangle()) }
                .buttonStyle(.plain).padding(.vertical, -14)
                .accessibilityLabel("Maybe. Confirm this track")
        } else {
            pill
        }
    }

    private var pill: some View {
        Text(confirm != nil ? "Maybe?" : matches > 1 ? "Maybe · \(matches) matches" : "Maybe").font(.caption2.weight(.semibold)).foregroundStyle(Theme.fg)
            .padding(.horizontal, 5).padding(.vertical, 1)
            .background(RoundedRectangle(cornerRadius: 4, style: .continuous).fill(Theme.track))
            .fixedSize()
    }
}

/// The cover's Wash behind everything: its colour running down into the ground, the blurred cover laid over it
/// at overlay blend, and the dot grid at .35.
struct Wash: View {
    let glow: URL?
    let height: CGFloat
    /// Where the upside-down blurred cover sits, in points: below the art on Now playing and the album
    /// sleeve (330), behind the large title on the artist page (-200).
    var glowY: CGFloat = 330
    /// The library pages' Wash (CoverColors.washStops `page`).
    var page = false
    /// A More like this tap's 600 ms settle, while a scrolled tap's copy is in the air.
    var settle: Animation? = nil
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        let colors = accent.colors
        let stops = accent.washStops(light: scheme == .light, page: page)
        GeometryReader { g in
            let k = g.size.width / 390
            ZStack(alignment: .topLeading) {
                LinearGradient(stops: stops, startPoint: .top, endPoint: .bottom)
                BlurredCover(url: glow, brightness: colors.glowBrightness)
                    .frame(width: 550 * k, height: 600 * k)
                    .rotationEffect(.degrees(180))
                    .blendMode(.overlay)
                    .opacity(0.5)
                    .offset(x: -80 * k, y: glowY * k)
                DotGrid().opacity(0.35)
            }
        }
        // A track change: Now playing's wash and blur settle over 400 ms (ease-in-out); the library pages keep 600 ms.
        .animation(settle ?? .easeInOut(duration: page ? 0.6 : (reduceMotion ? 0.2 : 0.4)), value: colors)
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// Thick rounded track inside the panel margins with the times under its ends (after Oto).
struct SeekBar: View {
    @Environment(Player.self) private var player
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var scrub: Double?

    var body: some View {
        let d = max(player.duration, 1)
        let t = scrub ?? player.position
        VStack(spacing: 4) {
            GeometryReader { g in
                let p = CGFloat(min(1, max(0, t / d)))
                let gaps = player.playingMix?.steps.map { Double($0.start) / d } ?? []
                ZStack(alignment: .leading) {
                    Capsule().fill(Theme.track).frame(height: 6).mask { TuneGaps(at: gaps) }
                    LoadedFill().frame(height: 6).mask { TuneGaps(at: gaps) }
                    // A glow sweeps the track, under the fill, while loading or retrying.
                    if player.buffering || (player.error != nil && !player.canSkipError) {
                        BufferSweep(color: accent.coral.opacity(0.45)).frame(height: 6).clipShape(Capsule())
                    }
                    Capsule().fill(accent.coral).frame(width: max(6, g.size.width * p), height: 6)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .mask { TuneGaps(at: gaps) }
                    Circle().fill(accent.coral).frame(width: 16, height: 16)
                        .shadow(color: .black.opacity(0.25), radius: 3, y: 2)
                        .scaleEffect(scrub != nil ? 1.4 : 1)
                        .offset(x: g.size.width * p - 8)
                }
                .frame(maxHeight: .infinity)
                .contentShape(Rectangle())
                .gesture(DragGesture(minimumDistance: 0)
                    .onChanged { v in scrub = Double(min(1, max(0, v.location.x / g.size.width))) * d }
                    .onEnded { _ in if let s = scrub { player.seek(to: s) }; scrub = nil })
                .animation(.spring(response: 0.2), value: scrub != nil)
            }
            .frame(height: 22)
            HStack {
                Text(fmt(t))
                Spacer()
                // Remaining or the track's length: Settings › Appearance.
                Text(app.settings.nowPlayingTime == .total ? fmt(d) : "-" + fmt(max(0, d - t)))
            }
            .font(.footnote).monospacedDigit().opacity(0.8)
        }
        .accessibilityElement()
        .accessibilityLabel("Seek")
        .accessibilityValue("\(fmt(t)) of \(fmt(d))")
        .accessibilityAdjustableAction { dir in
            player.seek(to: max(0, min(d, player.position + (dir == .increment ? 15 : -15))))
        }
    }
}

/// How much of the track has loaded, between the track and the played part. A view of its own: it reads the loaded
/// part, so only the fill redraws as the track loads. The played part and the knob lie over it.
struct LoadedFill: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private struct Fill: Hashable { let track: Date; let start: Double }

    var body: some View {
        if let part = player.loadedPart {
            let d = max(player.duration, 1)
            LoadedShape(start: min(1, max(0, part.lowerBound / d)), end: min(1, max(0, part.upperBound / d)))
                .fill(accent.coral.opacity(0.5))
                .animation(reduceMotion ? nil : .linear(duration: 0.5), value: part.upperBound)
                // Only growth moves. Another track, or a part that begins somewhere else, is a new fill and shows at once.
                .id(Fill(track: player.loadedAt, start: part.lowerBound))
        }
    }
}

/// A round-ended bar over a part of the width.
private struct LoadedShape: Shape {
    /// 0 to 1.
    let start: Double
    var end: Double
    var animatableData: Double { get { end } set { end = newValue } }
    func path(in r: CGRect) -> Path {
        let x = r.minX + r.width * start
        return Capsule().path(in: CGRect(x: x, y: r.minY, width: max(0, r.width * (end - start)), height: r.height))
    }
}

/// The seek bar in a mix: a 2pt gap where each tune begins. Whole outside a mix.
struct TuneGaps: Shape {
    /// The starts, 0 to 1.
    let at: [Double]
    func path(in r: CGRect) -> Path {
        var path = Path(), x = r.minX
        for start in at where start > 0 {
            let gap = r.minX + r.width * start - 1
            path.addRect(CGRect(x: x, y: r.minY, width: max(0, gap - x), height: r.height))
            x = gap + 2
        }
        path.addRect(CGRect(x: x, y: r.minY, width: max(0, r.maxX - x), height: r.height))
        return path
    }
}

extension EnvironmentValues {
    /// Holds BufferSweep still, 0 to 1, for shots.
    @Entry var sweepPhase: Double?
}

/// The web player's buffering shimmer (player-progress.tsx): a bar a quarter of the track wide sweeps left to right
/// over 1.2s, ease-in-out, repeating. With Reduce Motion on it's a still fill at half the opacity.
struct BufferSweep: View {
    let color: Color
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.sweepPhase) private var phase
    @State private var swept = false
    var body: some View {
        GeometryReader { g in
            if reduceMotion {
                color.opacity(0.5)
            } else if let phase {
                color.frame(width: g.size.width / 4).offset(x: g.size.width * (phase * 1.25 - 0.25))
            } else {
                color.frame(width: g.size.width / 4)
                    .offset(x: swept ? g.size.width : -g.size.width / 4)
                    .onAppear { withAnimation(.easeInOut(duration: 1.2).repeatForever(autoreverses: false)) { swept = true } }
            }
        }
        .clipped()
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

@Observable final class SheetScroll {
    var y: CGFloat = 0
    /// Now playing pulled down from the top: how far the whole player follows the finger.
    var pull: CGFloat = 0
    /// Fades the player out as a pull closes it into the mini player.
    var fade: Double = 1
}

/// Reads a page's scroll offset in a view of its own, so a scroll frame redraws only what follows the
/// offset (the wash's glow, the art's dimming) and not the page with its track list.
struct OffsetReader<Content: View>: View {
    let scroll: SheetScroll
    @ViewBuilder let content: (CGFloat) -> Content
    var body: some View { content(scroll.y) }
}

/// Status bar content colour for the screen under it: iOS 27's status bar placement; nil follows the theme.
/// Album and playlist pages: while the hero art is behind the status bar it's light, in either mode. Set through
/// the app and applied at the root, since a page inside a navigation stack can't set it itself.
struct HeroStatusBar: ViewModifier {
    @Environment(AppModel.self) private var app
    let overArt: Bool
    func body(content: Content) -> some View {
        content
            .onAppear { app.nav.heroStatusBar = overArt }
            .onChange(of: overArt) { _, v in app.nav.heroStatusBar = v }
            .onDisappear { app.nav.heroStatusBar = false }
    }
}

struct StatusBarScheme: ViewModifier {
    let scheme: ColorScheme?
    func body(content: Content) -> some View {
        if #available(iOS 27, *) { content.toolbarColorScheme(scheme, for: .statusBar) } else { content }
    }
}

/// An active shuffle or repeat sits on a 44pt glass circle (white .14; ink .091 on light).
struct ModeCircle: View {
    @Environment(\.colorScheme) private var scheme
    let on: Bool
    var size: CGFloat = 44
    var body: some View {
        Circle().fill(scheme == .light ? Color(UIColor(hex: 0x111821)).opacity(0.091) : Color.white.opacity(0.14))
            .frame(width: size, height: size).opacity(on ? 1 : 0)
    }
}
