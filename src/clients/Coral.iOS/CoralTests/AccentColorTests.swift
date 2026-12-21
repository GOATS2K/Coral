import SwiftUI
import UIKit
import XCTest
@testable import Coral

/// Task 386: the accent colours, the Wash and the progress and Equalizer colours are computed once per cover. Every
/// colour must stay exactly what main gave (0fdd9236), for every hue in both appearances.
@MainActor
final class AccentColorTests: XCTestCase {
    private let light = UITraitCollection(userInterfaceStyle: .light)
    private let dark = UITraitCollection(userInterfaceStyle: .dark)
    private let saturations = [0.0, 0.12, 0.3, 0.6, 1.0]

    private func rgba(_ c: UIColor, _ t: UITraitCollection) -> [CGFloat] {
        var r: CGFloat = 0, g: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
        c.resolvedColor(with: t).getRed(&r, green: &g, blue: &b, alpha: &a)
        return [r, g, b, a]
    }

    private func check(_ new: Color, _ old: (Bool) -> UIColor, _ what: String, _ c: CoverColors) {
        for (t, isLight) in [(light, true), (dark, false)] {
            XCTAssertEqual(rgba(UIColor(new), t), rgba(old(isLight), t), "\(what), hue \(c.hue), s \(c.saturation), light \(isLight)")
        }
    }

    func testColoursMatchMainForEveryHue() {
        let accent = Accent()
        for s in saturations {
            for h in 0..<360 {
                let c = CoverColors(hue: Double(h), saturation: s, meanLuminance: 0.4)
                accent.set(colors: c)
                let o = Old(c)
                check(accent.coral, { o.accent(light: $0) }, "coral", c)
                check(accent.lit, { $0 ? o.accent(light: true) : UIColor(hue: o.hue, saturation: 0.85, lightness: 0.70) }, "lit", c)
                let text = UIColor(hue: o.hue, saturation: 0.85, lightness: 0.85)
                check(accent.litText, { $0 ? o.accent(light: true) : text }, "litText", c)
                check(accent.playingText, { $0 ? Old.playingLight(o.hue) : text }, "playingText", c)
                check(accent.playingDots, { $0 ? Old.playingLight(o.hue) : o.secondary(light: false) }, "playingDots", c)
                check(accent.playingBars, { $0 ? Old.playingLight(o.hue) : UIColor(hue: o.hue, saturation: 0.85, lightness: 0.66) }, "playingBars", c)
                check(accent.coralGlow, { o.accentGlow(light: $0) }, "coralGlow", c)
                check(accent.pageCoral, { o.accent(light: $0, page: true) }, "pageCoral", c)
                check(accent.pageCoralGlow, { o.accentGlow(light: $0, page: true) }, "pageCoralGlow", c)
                let glass = UIColor(hue: o.hue, saturation: 0.85, lightness: max(0.72, Old.lightness(o.hue, 0.85, atLeast: 0.39)))
                check(accent.onDarkGlass, { _ in glass }, "onDarkGlass", c)
                check(accent.secondary, { o.secondary(light: $0) }, "secondary", c)
                // Main's ProgressBar.coral and EqColor.secondary.
                check(accent.progress, { $0 ? o.accent(light: true) : UIColor(hex: 0xFF8A7F) }, "progress", c)
                check(accent.eqSecondary, { $0 ? UIColor(hex: 0x4F5A67) : o.secondary(light: false) }, "eqSecondary", c)
                for isLight in [true, false] {
                    for page in [true, false] {
                        let new = accent.washStops(light: isLight, page: page)
                        let old = o.washStops(light: isLight, page: page)
                        XCTAssertEqual(new.count, old.count)
                        for (n, (oc, at)) in zip(new, old) {
                            let t = isLight ? light : dark
                            XCTAssertEqual(rgba(UIColor(n.color), t), rgba(oc, t), "wash, hue \(h), s \(s), light \(isLight), page \(page)")
                            XCTAssertEqual(n.location, CGFloat(at / 844))
                        }
                    }
                }
            }
        }
    }

    func testResolvingRunsNoSearch() {
        let accent = Accent()
        accent.set(colors: CoverColors(hue: 212, saturation: 0.5, meanLuminance: 0.3))
        let before = CoverColors.searchCount
        for _ in 0..<50 {
            for t in [light, dark] {
                for c in [accent.coral, accent.lit, accent.litText, accent.playingText, accent.playingDots, accent.playingBars, accent.coralGlow,
                          accent.pageCoral, accent.pageCoralGlow, accent.onDarkGlass, accent.secondary, accent.progress, accent.eqSecondary] {
                    _ = rgba(UIColor(c), t)
                }
                for page in [true, false] {
                    for s in accent.washStops(light: t == light, page: page) { _ = rgba(UIColor(s.color), t) }
                }
            }
        }
        XCTAssertEqual(CoverColors.searchCount, before)
    }

    func testSettingTheSameColoursRunsNoSearch() {
        let accent = Accent()
        let c = CoverColors(hue: 40, saturation: 0.7, meanLuminance: 0.5)
        accent.set(colors: c)
        let before = CoverColors.searchCount
        accent.set(colors: c)
        XCTAssertEqual(CoverColors.searchCount, before)
    }

    func testGlowCacheHasALimit() {
        XCTAssertEqual(GlowStore.shared.countLimit, 64)
    }
}

/// Main's formulas (Theme.swift at 0fdd9236), frozen, as the reference.
private struct Old {
    let hue, saturation: Double
    init(_ c: CoverColors) { hue = c.hue; saturation = c.saturation }

    private func accentS(light: Bool, page: Bool) -> Double {
        light ? 0.35 : page ? 0.85 : min(0.85, max(0.35, saturation * 1.6))
    }
    func accent(light: Bool, page: Bool = false) -> UIColor {
        let s = accentS(light: light, page: page)
        let l = light ? min(0.36, Self.lightness(hue, s, atMost: 0.07)) : max(0.66, Self.lightness(hue, s, atLeast: 0.21))
        return UIColor(hue: hue, saturation: s, lightness: l)
    }
    func accentGlow(light: Bool, page: Bool = false) -> UIColor { accent(light: light, page: page).withAlphaComponent(light ? 0.3 : 0.35) }
    func secondary(light: Bool) -> UIColor { UIColor(hue: hue, saturation: light ? 0.18 : 0.16, lightness: light ? 0.30 : 0.82) }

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

    static func playingLight(_ hue: Double) -> UIColor {
        var l = 0.36
        while l > 0.24, relativeLuminance(hue, 0.35, l) > 0.09 { l -= 0.02 }
        return UIColor(hue: hue, saturation: 0.35, lightness: l)
    }

    static func relativeLuminance(_ h: Double, _ s: Double, _ l: Double) -> Double {
        var r: CGFloat = 0, g: CGFloat = 0, b: CGFloat = 0, a: CGFloat = 0
        UIColor(hue: h, saturation: s, lightness: l).getRed(&r, green: &g, blue: &b, alpha: &a)
        let f = { (c: CGFloat) -> Double in let c = Double(c); return c <= 0.04045 ? c / 12.92 : pow((c + 0.055) / 1.055, 2.4) }
        return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b)
    }
    static func lightness(_ h: Double, _ s: Double, atMost cap: Double) -> Double {
        var lo = 0.0, hi = 0.6
        for _ in 0..<30 { let m = (lo + hi) / 2; if relativeLuminance(h, s, m) <= cap { lo = m } else { hi = m } }
        return lo
    }
    static func lightness(_ h: Double, _ s: Double, atLeast floor: Double) -> Double {
        var lo = 0.5, hi = 1.0
        for _ in 0..<30 { let m = (lo + hi) / 2; if relativeLuminance(h, s, m) >= floor { hi = m } else { lo = m } }
        return hi
    }
}
