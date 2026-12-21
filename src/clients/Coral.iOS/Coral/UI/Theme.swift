import Observation
import SwiftUI
import UIKit

/// The "Quiet Y2K" tokens: Soft Club palette, frosted glass lit by the cover,
/// Starlight Dynamics dot grid. Every colour follows light/dark on its own.
enum Theme {
    private static func dyn(_ dark: UInt32, _ light: UInt32, _ da: CGFloat = 1, _ la: CGFloat = 1) -> Color {
        Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: light, alpha: la) : UIColor(hex: dark, alpha: da) })
    }

    static let ground = dyn(0x0F1318, 0xE3E9EF)
    static let fg = dyn(0xEEF2F6, 0x111821)
    static let dim = dyn(0xB8C1CC, 0x4F5A67)
    static let dot1 = dyn(0x46505C, 0x9AA6B3)
    static let dot2 = dyn(0x3A434E, 0xAAB4C0)
    static let glass = dyn(0x1E242C, 0xFFFFFF, 0.36, 0.34)
    static let edge = dyn(0xFFFFFF, 0xFFFFFF, 0.10, 0.75)
    static let sheen = dyn(0xFFFFFF, 0xFFFFFF, 0.14, 0.9)
    static let track = dyn(0xFFFFFF, 0x111821, 0.16, 0.14)
    static let sticky = dyn(0x14191F, 0xECF1F6, 0.86, 0.86)
    static let press = dyn(0xFFFFFF, 0x111821, 0.08, 0.07)
    static let line = dyn(0xFFFFFF, 0x111821, 0.08, 0.08)
    static let onCoral = dyn(0x10141A, 0xFFFFFF)
    /// Secondary text in the tab bar's accessory.
    static let accessoryDim = dyn(0xC9D0D8, 0x4F5A67)
    static let glowOpacity = 0.8
    static let onArt = Color(red: 0.957, green: 0.965, blue: 0.973)
    static let ease = Animation.timingCurve(0.22, 1, 0.36, 1, duration: 0.5)
}

/// Colours taken from whatever cover is lighting the screen: the cover's main colour picks the hue; accent, cover-tinted secondary text and the Wash
/// behind Now playing all follow from it, with lightness capped so text on them keeps its contrast.
struct CoverColors: Equatable {
    var hue = 5.0          // degrees
    var saturation = 1.0   // HSL saturation of the picked colour
    var meanLuminance = 0.5

    static let none = CoverColors()

    /// The library pages always use 85% on dark (`page: true`). Light mode is a flat 35% everywhere.
    private func accentS(light: Bool, page: Bool) -> Double {
        light ? 0.35 : page ? 0.85 : min(0.85, max(0.35, saturation * 1.6))
    }
    /// 36% / 66% lightness, held to a luminance that keeps 4.5:1 for 17pt text: white on the accent and the accent
    /// as text on the light Wash, whose top is floored at .52 (≤ .07) in light mode, ink #10141A on the accent in dark mode (≥ .21). Yellow and
    /// green covers otherwise gave 2–3:1 in light mode, blue ones 3.9:1 in dark mode.
    func accent(light: Bool, page: Bool = false) -> UIColor {
        let s = accentS(light: light, page: page)
        let l = light ? min(0.36, Self.lightness(hue, s, atMost: 0.07)) : max(0.66, Self.lightness(hue, s, atLeast: 0.21))
        return UIColor(hue: hue, saturation: s, lightness: l)
    }
    func accentGlow(light: Bool, page: Bool = false) -> UIColor { accent(light: light, page: page).withAlphaComponent(light ? 0.3 : 0.35) }
    func secondary(light: Bool) -> UIColor { UIColor(hue: hue, saturation: light ? 0.18 : 0.16, lightness: light ? 0.30 : 0.82) }

    /// The Wash: the cover's colour runs down from the art and fades into the ground at the bottom. Stops at
    /// 0, 390 and 600pt (of an 844pt screen), with relative luminance capped (dark) or floored (light).
    /// `page`: the album, artist and discography pages: in light mode fixed 80/83/86% lightness
    /// with saturation s, .88s, .72s; in dark mode at most 35/31/23%, then held under the luminance cap.
    func washStops(light: Bool, page: Bool = false) -> [(UIColor, Double)] {
        let clamp = { (x: Double, a: Double, b: Double) in min(b, max(a, x)) }
        let s1 = clamp(saturation * 1.25, 0.2, 0.5)
        let sats = page ? [s1, s1 * 0.88, s1 * 0.72] : [s1, clamp(saturation * 1.1, 0.18, 0.44), clamp(saturation * 0.9, 0.14, 0.36)]
        let lums = light ? [0.52, 0.58, 0.66] : [0.075, 0.055, 0.032]
        let hues = [hue, hue - 2, hue - 6]
        var out: [(UIColor, Double)] = []
        for i in 0..<3 {
            let h = (hues[i] + 360).truncatingRemainder(dividingBy: 360)
            let l: Double = switch (light, page) {
            case (true, true): [0.80, 0.83, 0.86][i]
            case (true, false): Self.lightness(h, sats[i], atLeast: lums[i])
            case (false, true): min([0.35, 0.31, 0.23][i], Self.lightness(h, sats[i], atMost: lums[i]))
            case (false, false): Self.lightness(h, sats[i], atMost: lums[i])
            }
            out.append((UIColor(hue: h, saturation: sats[i], lightness: l), [0, 390, 600][i]))
        }
        out.append((light ? UIColor(hex: 0xE3E9EF) : UIColor(hex: 0x0F1318), 844))
        return out
    }

    /// Brightness that brings the cover's mean to mid-grey, for the overlay-blended glow.
    var glowBrightness: Double { min(3, max(0.4, 0.5 / max(meanLuminance, 0.02))) }

    #if DEBUG
    /// How many lightness searches have run (the two binary searches and `Accent.playingLight`), for the perf run and
    /// the tests: they belong in `Accent.set(colors:)`, never in a render or a colour resolve.
    nonisolated(unsafe) static var searchCount = 0   // Debug only, read and written on the main thread.
    #endif

    static func relativeLuminance(_ h: Double, _ s: Double, _ l: Double) -> Double {
        var r: CGFloat = 0, g: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
        UIColor(hue: h, saturation: s, lightness: l).getRed(&r, green: &g, blue: &b, alpha: &a)
        let f = { (c: CGFloat) -> Double in let c = Double(c); return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4) }
        return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b)
    }
    static func lightness(_ h: Double, _ s: Double, atMost cap: Double) -> Double {
        #if DEBUG
        searchCount += 1
        #endif
        var lo = 0.0, hi = 0.6
        for _ in 0..<30 { let m = (lo + hi) / 2; if relativeLuminance(h, s, m) <= cap { lo = m } else { hi = m } }
        return lo
    }
    static func lightness(_ h: Double, _ s: Double, atLeast floor: Double) -> Double {
        #if DEBUG
        searchCount += 1
        #endif
        var lo = 0.5, hi = 1.0
        for _ in 0..<30 { let m = (lo + hi) / 2; if relativeLuminance(h, s, m) >= floor { hi = m } else { lo = m } }
        return hi
    }
}

/// The colours tinted from the cover that lights the screen. `Lighting` sets them: the app's chrome has one `Accent`
/// and each tab has its own, so a page lighting its tab leaves the hidden tabs as they were.
@MainActor @Observable
final class Accent {
    private(set) var colors = CoverColors.none
    /// The cover currently used as the light source behind everything.
    private(set) var glow: URL?
    /// The colours below, computed once per change of `colors`: two reads give the same `Color`, so an unchanged
    /// tint or fill doesn't count as a change, and the dynamic providers only pick light or dark.
    private var palette = Palette(.none)

    var coral: Color { palette.coral }
    /// Active shuffle, repeat and ∞: hsl(hue 85% 70%) on dark, the accent on light.
    var lit: Color { palette.lit }
    /// A colour in the cover's hue (the empty playlist's field: hsl(h 40% 30%) → hsl(h 30% 16%)).
    func hsl(_ saturation: Double, _ lightness: Double) -> Color {
        Color(UIColor(hue: colors.hue, saturation: saturation, lightness: lightness))
    }
    /// Accent text over washes and glass (See all, the playing title): hsl(hue 85% 85%) on dark (≥4.5:1 for every hue
    /// at wash luminance 0.075); the accent on light.
    var litText: Color { palette.litText }
    /// The playing title on artwork lists: litText on dark, hsl(hue 35% 36%) on light.
    var playingText: Color { palette.playingText }
    /// A playing More like this row's ··· (light: the playing text colour; dark: the secondary).
    var playingDots: Color { palette.playingDots }

    /// Light playing text, bars and ···: hsl(h 35% 36%), 2 points darker at a time until it reaches 4.5:1, floor 24%.
    /// Measured against the darkest light Wash a playing row sits on (the artist page's, luminance 0.58), so it
    /// passes on every page: (0.58 + 0.05) / 4.5 − 0.05 = 0.09.
    nonisolated static func playingLight(_ hue: Double) -> UIColor {
        #if DEBUG
        CoverColors.searchCount += 1
        #endif
        var l = 0.36
        while l > 0.24, CoverColors.relativeLuminance(hue, 0.35, l) > 0.09 { l -= 0.02 }
        return UIColor(hue: hue, saturation: 0.35, lightness: l)
    }
    /// The playing bars on album pages: hsl(hue 85% 66%) on dark, hsl(hue 35% 36%) on light.
    var playingBars: Color { palette.playingBars }
    var coralGlow: Color { palette.coralGlow }
    /// The accent on the album, artist and discography pages: hsl(h 85% L).
    var pageCoral: Color { palette.pageCoral }
    var pageCoralGlow: Color { palette.pageCoralGlow }
    /// Accent text on the dark glass over the art, in either appearance (Playing elsewhere): hsl(h 85% 72%), raised
    /// to relative luminance .39 so 15pt text keeps 4.5:1 on the .55 glass over a white-topped cover (lum ≤ .047).
    var onDarkGlass: Color { palette.onDarkGlass }
    /// Secondary text tinted by the cover (Now playing).
    var secondary: Color { palette.secondary }
    /// Now playing's progress fill: #FF8A7F on dark, the accent on light.
    var progress: Color { palette.progress }
    /// The Equalizer's secondary text: #4F5A67 on light, the cover-tinted secondary on dark.
    var eqSecondary: Color { palette.eqSecondary }
    /// The Wash's gradient (`CoverColors.washStops`), computed once per change of `colors`.
    func washStops(light: Bool, page: Bool) -> [Gradient.Stop] { palette.wash[(light ? 2 : 0) + (page ? 1 : 0)] }

    /// Set by `Lighting`, inside its animation. Equal values change nothing, so the views that read them stay put.
    func set(colors c: CoverColors) {
        guard c != colors else { return }
        colors = c
        palette = Palette(c)
    }

    func set(glow url: URL?) {
        guard url != glow else { return }
        glow = url
    }

    private nonisolated struct Palette {
        let coral, lit, litText, playingText, playingDots, playingBars, coralGlow, pageCoral, pageCoralGlow, onDarkGlass, secondary: Color
        let progress, eqSecondary: Color
        /// Dark, dark page, light, light page.
        let wash: [[Gradient.Stop]]

        init(_ c: CoverColors) {
            let playingLight = Accent.playingLight(c.hue)
            let accentLight = c.accent(light: true)
            coral = Self.pick(accentLight, c.accent(light: false))
            lit = Self.pick(accentLight, UIColor(hue: c.hue, saturation: 0.85, lightness: 0.70))
            let text = UIColor(hue: c.hue, saturation: 0.85, lightness: 0.85)
            litText = Self.pick(accentLight, text)
            playingText = Self.pick(playingLight, text)
            playingDots = Self.pick(playingLight, c.secondary(light: false))
            playingBars = Self.pick(playingLight, UIColor(hue: c.hue, saturation: 0.85, lightness: 0.66))
            coralGlow = Self.pick(c.accentGlow(light: true), c.accentGlow(light: false))
            pageCoral = Self.pick(c.accent(light: true, page: true), c.accent(light: false, page: true))
            pageCoralGlow = Self.pick(c.accentGlow(light: true, page: true), c.accentGlow(light: false, page: true))
            onDarkGlass = Color(UIColor(hue: c.hue, saturation: 0.85, lightness: max(0.72, CoverColors.lightness(c.hue, 0.85, atLeast: 0.39))))
            secondary = Self.pick(c.secondary(light: true), c.secondary(light: false))
            progress = Self.pick(accentLight, UIColor(hex: 0xFF8A7F))
            eqSecondary = Self.pick(UIColor(hex: 0x4F5A67), c.secondary(light: false))
            wash = [(false, false), (false, true), (true, false), (true, true)].map { light, page in
                c.washStops(light: light, page: page).map { Gradient.Stop(color: Color($0.0), location: $0.1 / 844) }
            }
        }

        /// A dynamic colour that only picks between two computed ones.
        static func pick(_ light: UIColor, _ dark: UIColor) -> Color {
            Color(UIColor { $0.userInterfaceStyle == .light ? light : dark })
        }
    }
}

extension UIColor {
    convenience init(hex: UInt32, alpha: CGFloat = 1) {
        self.init(red: CGFloat((hex >> 16) & 0xFF) / 255, green: CGFloat((hex >> 8) & 0xFF) / 255, blue: CGFloat(hex & 0xFF) / 255, alpha: alpha)
    }

    /// CSS hsl(): hue in degrees, saturation and lightness 0...1.
    convenience init(hue: Double, saturation s: Double, lightness l: Double) {
        let c = (1 - abs(2 * l - 1)) * s
        let hp = hue / 60
        let x = c * (1 - abs(hp.truncatingRemainder(dividingBy: 2) - 1))
        let (r, g, b): (Double, Double, Double) = switch hp {
        case 0..<1: (c, x, 0)
        case 1..<2: (x, c, 0)
        case 2..<3: (0, c, x)
        case 3..<4: (0, x, c)
        case 4..<5: (x, 0, c)
        default: (c, 0, x)
        }
        let m = l - c / 2
        self.init(red: r + m, green: g + m, blue: b + m, alpha: 1)
    }
}

// MARK: Surfaces

/// Frosted glass: blur, a translucent tint, a hairline edge and a brighter top sheen.
struct Glass<S: InsettableShape>: ViewModifier {
    let shape: S
    func body(content: Content) -> some View {
        content
            .background {
                shape.fill(.ultraThinMaterial)
                    .overlay(shape.fill(Theme.glass))
                    .overlay(shape.strokeBorder(Theme.edge, lineWidth: 1))
                    .overlay(alignment: .top) {
                        shape.strokeBorder(LinearGradient(colors: [Theme.sheen, .clear], startPoint: .top, endPoint: .init(x: 0.5, y: 0.08)), lineWidth: 1)
                    }
            }
    }
}

/// A neutral glass capsule (the Discography's layout switch): it doesn't take on the Wash's colour.
/// Dark: rgba(28,33,40,.42), white .12 ring, .28 top light, .06 bottom light. Light: white .55, ink .08 ring, white .9 top light.
struct LgGlass<S: InsettableShape>: View {
    var shape: S
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        let light = scheme == .light
        let ink = Color(UIColor(hex: 0x111821))
        shape.fill(.ultraThinMaterial)
            .overlay(shape.fill(light ? Color.white.opacity(0.55) : Color(red: 28 / 255, green: 33 / 255, blue: 40 / 255).opacity(0.42)))
            .overlay(shape.strokeBorder(light ? ink.opacity(0.08) : Color.white.opacity(0.12), lineWidth: 1))
            .overlay {
                shape.strokeBorder(LinearGradient(stops: [.init(color: .white.opacity(light ? 0.9 : 0.28), location: 0), .init(color: .clear, location: 0.12),
                                                             .init(color: .clear, location: 0.88), .init(color: .white.opacity(light ? 0 : 0.06), location: 1)],
                                                      startPoint: .top, endPoint: .bottom), lineWidth: 1)
            }
            .shadow(color: light ? ink.opacity(0.14) : .black.opacity(0.35), radius: 12, y: 8)
    }
}

extension LgGlass where S == Capsule {
    init() { shape = Capsule() }
}

extension View {
    func glass<S: InsettableShape>(_ shape: S) -> some View { modifier(Glass(shape: shape)) }
    func glass(radius: CGFloat) -> some View { glass(RoundedRectangle(cornerRadius: radius, style: .continuous)) }
}

/// The cover as light source behind the hub: a blurred, saturated, upside-down copy in the top left
/// at .35. Crossfades when it changes.
struct CoverGlow: View {
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        GeometryReader { geo in
            let k = geo.size.width / 390
            BlurredCover(url: accent.glow)
                .frame(width: 560 * k, height: 560 * k)
                .rotationEffect(.degrees(180))
                // Softer in light mode so #4F5A67 text over it keeps 4.5:1.
                .opacity(scheme == .light ? 0.22 : 0.35)
                .position(x: (-120 + 280) * k, y: (-160 + 280) * k)
        }
        .ignoresSafeArea()
        .allowsHitTesting(false)
        .accessibilityHidden(true)
    }
}

/// A 44pt circular icon button that shrinks when pressed.
struct IconButtonStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .contentShape(Circle())
            .scaleEffect(configuration.isPressed ? 0.9 : 1)
            .animation(.spring(response: 0.25, dampingFraction: 0.7), value: configuration.isPressed)
    }
}

/// Cards shrink slightly when pressed.
struct PressStyle: ButtonStyle {
    var scale: CGFloat = 0.97
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .contentShape(Rectangle())
            .scaleEffect(configuration.isPressed ? scale : 1)
            .animation(.spring(response: 0.3, dampingFraction: 0.8), value: configuration.isPressed)
    }
}

/// Rows highlight instead of shrinking.
struct RowStyle: ButtonStyle {
    func makeBody(configuration: Configuration) -> some View {
        configuration.label
            .contentShape(Rectangle())
            .background(configuration.isPressed ? Theme.press : .clear)
    }
}

func fmt(_ s: Double) -> String {
    guard s.isFinite else { return "0:00" }
    let t = max(0, Int(s)), h = t / 3600, m = t % 3600 / 60, x = t % 60
    return h > 0 ? String(format: "%d:%02d:%02d", h, m, x) : String(format: "%d:%02d", m, x)
}

func plural(_ n: Int, _ w: String) -> String { "\(n.formatted()) \(w)\(n == 1 ? "" : "s")" }
