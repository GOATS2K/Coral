import SwiftUI

/// R17Equalizer over Now playing (from More options): its own navigation stack, with "Now playing" as the back button.
struct EqualizerScreen: View {
    let close: () -> Void
    @Environment(Player.self) private var player
    var body: some View {
        NavigationStack {
            EqualizerPage(device: player.equalizer.current)
                .plainBack("Now playing", action: close)
        }
        .tint(Theme.fg)
    }
}

/// One device's curve: its switch, the 10-band graph (drag a point), presets, preamp, then the other devices.
struct EqualizerPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let device: String

    var body: some View {
        let eq = player.equalizer
        GeometryReader { geo in
            ZStack(alignment: .top) {
                Wash(colors: accent.colors, glow: app.api?.url(player.current?.artwork?.medium),
                     height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom)
                    .ignoresSafeArea()
                ScrollView {
                    if let curve = eq.curves[device] {
                        VStack(alignment: .leading, spacing: 0) {
                            deviceCard(curve)
                            EqGraph(gains: curve.gains) { i, g in eq.setBand(device, i, g) }.padding(.top, 16)
                                // The chart's axis labels can't reflow in its fixed geometry: cap them (HIG allows it in graphics).
                                .dynamicTypeSize(...DynamicTypeSize.xxLarge)
                            presets(curve).padding(.top, 8)
                            preamp(curve).padding(.top, 8)
                            if device == eq.current, !eq.others.isEmpty { others(eq).padding(.top, 24) }
                        }
                        .padding(.horizontal, 16).padding(.top, 8).padding(.bottom, 40)
                    }
                }
            }
        }
        .foregroundStyle(Theme.fg)
        .navigationTitle("Equalizer")
        .navigationBarTitleDisplayMode(.large)
        .toolbar { PlainToolbarButton(title: "Reset") { eq.reset(device) } }
    }

    private func deviceCard(_ c: Equalizer.Curve) -> some View {
        HStack(spacing: 12) {
            Image(systemName: c.kind.symbol).font(.system(size: 18)).frame(width: 40, height: 40)
                .background(Circle().fill(EqColor.tile))
                .overlay(Circle().strokeBorder(EqColor.tileRing))
            VStack(alignment: .leading, spacing: 0) {
                Text(c.name).font(.headline).lineLimit(2)
                if device == player.equalizer.current {
                    Text(c.kind == .headphones ? "Playing through these now" : "Playing through this now")
                        .font(.footnote).foregroundStyle(EqColor.secondary(accent))
                }
            }
            Spacer(minLength: 8)
            Toggle("", isOn: Binding(get: { c.on }, set: { on in player.equalizer.update(device) { $0.on = on } }))
                .labelsHidden().tint(accent.coral)
                .accessibilityLabel("Equalizer on for this device")
        }
        .padding(.horizontal, 12).padding(.vertical, 6).frame(minHeight: 64)
        .modifier(EqCard(radius: 16))
    }

    private func presets(_ c: Equalizer.Curve) -> some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 8) {
                ForEach(Equalizer.Preset.allCases, id: \.self) { p in
                    let on = c.preset == p
                    Button { player.equalizer.choose(device, p) } label: {
                        Text(p.rawValue).font(.subheadline.weight(on ? .semibold : .regular))
                            .foregroundStyle(on ? Theme.onCoral : Theme.fg)
                            .padding(.horizontal, 14).padding(.vertical, 4).frame(minHeight: 32)
                            .background(Capsule().fill(on ? AnyShapeStyle(accent.coral) : AnyShapeStyle(EqColor.pill)))
                            .overlay(Capsule().strokeBorder(EqColor.pillRing.opacity(on ? 0 : 1)))
                            .frame(height: 44).contentShape(Rectangle())
                    }
                    .buttonStyle(PressStyle())
                    .accessibilityAddTraits(on ? .isSelected : [])
                }
            }
            .padding(.horizontal, 16)
        }
        .padding(.horizontal, -16)
    }

    private func preamp(_ c: Equalizer.Curve) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("Preamp").font(.body)
                Spacer()
                Text("Auto").font(.subheadline).foregroundStyle(EqColor.secondary(accent))
                Toggle("", isOn: Binding(get: { c.autoPreamp }, set: { a in
                    player.equalizer.update(device) { $0.manualPreamp = $0.preamp; $0.autoPreamp = a }
                }))
                .labelsHidden().tint(accent.coral)
                .accessibilityLabel("Automatic preamp")
            }
            if c.autoPreamp {
                Text(db(c.preamp)).font(.title2.weight(.semibold)).monospacedDigit().padding(.top, 8)
                let peak = c.gains.enumerated().max { $0.element < $1.element }
                if let peak, peak.element > 0 {
                    Text("Lowered by your biggest boost\n\(db(peak.element)) at \(Self.freqHz(Equalizer.bands[peak.offset]))")
                        .font(.footnote).foregroundStyle(EqColor.secondary(accent)).padding(.top, 2)
                }
            } else {
                HStack {
                    PreampSlider(value: c.manualPreamp) { v in player.equalizer.update(device) { $0.manualPreamp = v } }
                        .accessibilityLabel("Preamp")
                        .accessibilityValue(db(c.manualPreamp))
                    Text(db(c.manualPreamp)).font(.headline).monospacedDigit()
                        .lineLimit(1).fixedSize().frame(minWidth: 64, alignment: .trailing)
                }
                .padding(.top, 10)
                if c.headroomShortfall > 0 {
                    Label { Text("Loud peaks can clip by up to \(db(c.headroomShortfall))") } icon: { Image(systemName: "exclamationmark.triangle") }
                        .font(.system(size: 13)).padding(.top, 8)
                }
            }
        }
        .padding(.horizontal, 16).padding(.top, 12).padding(.bottom, 14)
        .modifier(EqCard(radius: 16))
    }

    private func others(_ eq: Equalizer) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            Text("Other devices").font(.title2.weight(.bold)).padding(.bottom, 4)
                .accessibilityAddTraits(.isHeader)
            ForEach(eq.others, id: \.id) { o in
                NavigationLink { EqualizerPage(device: o.id).plainBack("Equalizer") } label: {
                    HStack(spacing: 12) {
                        Image(systemName: o.curve.kind.symbol).font(.system(size: 20)).frame(width: 48, height: 48)
                            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(EqColor.tile))
                            .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(EqColor.tileRing))
                        VStack(alignment: .leading, spacing: 0) {
                            Text(o.curve.name).font(.body).lineLimit(1)
                            Text(o.curve.summary).font(.subheadline).foregroundStyle(EqColor.secondary(accent))
                        }
                        Spacer(minLength: 8)
                        Sparkline(gains: o.curve.on ? o.curve.gains : Array(repeating: 0, count: 10)).frame(width: 56, height: 24)
                            .accessibilityHidden(true)
                        Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(EqColor.secondary(accent))
                    }
                    .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
                }
                .buttonStyle(RowStyle())
                .overlay(alignment: .bottom) { EqColor.rowLine.frame(height: 0.5).padding(.leading, 60) }
                .accessibilityLabel("\(o.curve.name), \(o.curve.summary)")
            }
        }
    }

    private func db(_ v: Double) -> String { String(format: "%@%.1f dB", v > 0 ? "+" : v < 0 ? "−" : "", abs(v)) }

    static func freq(_ f: Double) -> String { f >= 1000 ? "\(Int(f / 1000))k" : "\(Int(f))" }
    static func freqHz(_ f: Double) -> String { f >= 1000 ? "\(Int(f / 1000)) kHz" : "\(Int(f)) Hz" }
}

/// R17Equalizer / R29EqualizerLight tokens.
private enum EqColor {
    static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let ink = UIColor(hex: 0x111821)
    /// Cards: ground .22 with a white .08 ring; light: rgba(227,233,239,.52) with an ink .056 ring.
    static let card = dyn(UIColor(hex: 0xE3E9EF, alpha: 0.52), UIColor(hex: 0x0F1318, alpha: 0.22))
    static let ring = dyn(ink.withAlphaComponent(0.056), .white.withAlphaComponent(0.08))
    static let tile = dyn(ink.withAlphaComponent(0.07), .white.withAlphaComponent(0.1))
    static let tileRing = dyn(ink.withAlphaComponent(0.07), .white.withAlphaComponent(0.1))
    static let grid = dyn(ink.withAlphaComponent(0.08), .white.withAlphaComponent(0.08))
    static let zero = dyn(ink.withAlphaComponent(0.2), .white.withAlphaComponent(0.22))
    /// Points: #F4F6F8 on dark, ink on light (R29EqualizerLight).
    static let point = dyn(ink, UIColor(hex: 0xF4F6F8))
    /// Preset pills: ground .24 with a white .12 ring; light: ink .091 with a white .8 ring.
    static let pill = dyn(UIColor(hex: 0xE3E9EF, alpha: 0.54), UIColor(hex: 0x080A0E, alpha: 0.24))
    static let pillRing = dyn(ink.withAlphaComponent(0.084), .white.withAlphaComponent(0.12))
    /// The sparkline's zero line.
    static let spark0 = dyn(ink.withAlphaComponent(0.112), .white.withAlphaComponent(0.16))
    /// Lines under the Other devices rows.
    static let rowLine = dyn(ink.withAlphaComponent(0.112), .white.withAlphaComponent(0.16))
    /// Secondary text: #4F5A67 on light (R29EqualizerLight); the cover-tinted secondary on dark.
    static func secondary(_ accent: Accent) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x4F5A67) : UIColor(accent.secondary) }) }
    /// The drag bubble: rgba(30,36,44,.82) glass.
    static let bubble = Color(UIColor(hex: 0x1E242C, alpha: 0.82))
}

private struct EqCard: ViewModifier {
    let radius: CGFloat
    func body(content: Content) -> some View {
        content
            .background(RoundedRectangle(cornerRadius: radius, style: .continuous).fill(EqColor.card))
            .overlay(RoundedRectangle(cornerRadius: radius, style: .continuous).strokeBorder(EqColor.ring))
    }
}

/// The 10-band graph (R17Equalizer): ±12 dB grid from x 14 to 318, bands 32pt apart from x 22, a smooth coral
/// curve with a fill down to the 0 line, and a point per band to drag in 0.5 dB steps. While dragging (R17EqDrag):
/// a bigger point with a halo, a dashed guide, the band's label in bold and a glass bubble with the value.
private struct EqGraph: View {
    @Environment(Accent.self) private var accent
    let gains: [Double]
    let set: (Int, Double) -> Void
    @State private var dragging: Int?

    private let top: CGFloat = 22, plot: CGFloat = 148, first: CGFloat = 22, step: CGFloat = 32
    private let gridLeft: CGFloat = 14, gridRight: CGFloat = 318

    private func pt(_ i: Int) -> CGPoint {
        CGPoint(x: first + CGFloat(i) * step, y: top + plot / 2 - CGFloat(gains[i] / 12) * plot / 2)
    }

    private var curve: Path {
        Path { p in
            p.move(to: pt(0))
            for i in 1..<gains.count {
                let a = pt(i - 1), b = pt(i)
                p.addCurve(to: b, control1: CGPoint(x: a.x + step / 3, y: a.y), control2: CGPoint(x: b.x - step / 3, y: b.y))
            }
        }
    }

    var body: some View {
        let zero = top + plot / 2
        ZStack(alignment: .topLeading) {
            ForEach([12.0, 6, 0, -6, -12], id: \.self) { d in
                let y = top + plot / 2 - CGFloat(d / 12) * plot / 2
                Rectangle().fill(d == 0 ? EqColor.zero : EqColor.grid).frame(width: gridRight - gridLeft, height: 1).offset(x: gridLeft, y: y)
                if d.truncatingRemainder(dividingBy: 12) == 0 {
                    Text(d > 0 ? "+12" : d < 0 ? "−12" : "0").font(.footnote).monospacedDigit().foregroundStyle(EqColor.secondary(accent)).lineLimit(1).minimumScaleFactor(0.6)
                        .frame(width: 26, alignment: .trailing)
                        .offset(x: 346 - 26, y: y - 8)
                }
            }
            if let i = dragging {
                Path { p in p.move(to: CGPoint(x: pt(i).x, y: 12)); p.addLine(to: CGPoint(x: pt(i).x, y: 176)) }
                    .stroke(Color(UIColor(hex: 0xEEF2F6)).opacity(0.35), style: StrokeStyle(lineWidth: 1, dash: [3, 4]))
            }
            // Fill between the curve and the 0 line: coral .42 at the top, .04 at the 0 line.
            Path { p in
                p.addPath(curve)
                p.addLine(to: CGPoint(x: pt(gains.count - 1).x, y: zero))
                p.addLine(to: CGPoint(x: pt(0).x, y: zero))
                p.closeSubpath()
            }
            .fill(LinearGradient(colors: [accent.coral.opacity(0.42), accent.coral.opacity(0.04)],
                                 startPoint: UnitPoint(x: 0.5, y: top / 216), endPoint: UnitPoint(x: 0.5, y: zero / 216)))
            curve.stroke(accent.coral, style: StrokeStyle(lineWidth: 3, lineCap: .round))
            ForEach(gains.indices, id: \.self) { i in
                let p = pt(i)
                let on = dragging == i
                if on { Circle().fill(accent.coral.opacity(0.22)).frame(width: 28, height: 28).position(p) }
                Circle().fill(EqColor.point).overlay(Circle().strokeBorder(accent.coral, lineWidth: on ? 3 : 2.5))
                    .frame(width: on ? 18 : 13, height: on ? 18 : 13)
                    .position(p)
                Text(EqualizerPage.freq(Equalizer.bands[i])).font(.footnote.weight(on ? .semibold : .regular)).monospacedDigit().lineLimit(1).minimumScaleFactor(0.5)
                    .frame(width: 30)
                    .foregroundStyle(on ? Theme.fg : accent.secondary)
                    .position(x: p.x, y: top + plot + 23)
            }
            if let i = dragging {
                let p = pt(i)
                VStack(spacing: 0) {
                    Text(String(format: "%@%.1f dB", gains[i] > 0 ? "+" : gains[i] < 0 ? "−" : "", abs(gains[i])))
                        .font(.headline).monospacedDigit().foregroundStyle(Color(UIColor(hex: 0xEEF2F6)))
                    Text(EqualizerPage.freqHz(Equalizer.bands[i])).font(.footnote).foregroundStyle(EqColor.secondary(accent))
                }
                .frame(width: 104, height: 44)
                .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(.ultraThinMaterial).overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(EqColor.bubble)))
                .overlay(RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(Color.white.opacity(0.1)))
                .shadow(color: .black.opacity(0.35), radius: 12, y: 10)
                .environment(\.colorScheme, .dark)
                .position(x: min(max(p.x, 60), gridRight - 40), y: p.y - 40)
            }
        }
        .frame(maxWidth: .infinity, minHeight: 216, maxHeight: 216, alignment: .topLeading)
        .contentShape(Rectangle())
        .gesture(DragGesture(minimumDistance: 0)
            .onChanged { v in
                let i = dragging ?? min(gains.count - 1, max(0, Int(((v.startLocation.x - first) / step).rounded())))
                dragging = i
                set(i, Double((top + plot / 2 - v.location.y) / (plot / 2)) * 12)
            }
            .onEnded { _ in dragging = nil })
        .modifier(EqCard(radius: 20))
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Equalizer bands")
        .overlay {
            // VoiceOver: one adjustable element per band, a column centred on its dot over the plot only
            // (the dB labels on the right are left out), so each band's frame sits on its own dot.
            ZStack(alignment: .topLeading) {
                ForEach(gains.indices, id: \.self) { i in
                    Color.clear
                        .frame(width: step, height: plot + top * 2)
                        .position(x: first + CGFloat(i) * step, y: top + plot / 2)
                        .accessibilityElement()
                        .accessibilityLabel(EqualizerPage.freqHz(Equalizer.bands[i]))
                        .accessibilityValue(String(format: "%.1f dB", gains[i]))
                        .accessibilityAdjustableAction { d in set(i, gains[i] + (d == .increment ? 0.5 : -0.5)) }
                }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .topLeading)
            .allowsHitTesting(false)
        }
    }
}

/// The small curve beside each other device.
struct Sparkline: View {
    let gains: [Double]
    var body: some View {
        GeometryReader { g in
            let step = (g.size.width - 4) / CGFloat(gains.count - 1)
            let pt = { (i: Int) in CGPoint(x: 2 + CGFloat(i) * step, y: g.size.height / 2 - CGFloat(gains[i] / 12) * (g.size.height / 2 - 3)) }
            ZStack {
                EqColor.spark0.frame(height: 1).position(x: g.size.width / 2, y: g.size.height / 2)
                // The same smooth curve as the big graph (R17Equalizer's device rows).
                Path { p in
                    p.move(to: pt(0))
                    for i in 1..<gains.count {
                        let a = pt(i - 1), b = pt(i)
                        p.addCurve(to: b, control1: CGPoint(x: a.x + step / 3, y: a.y), control2: CGPoint(x: b.x - step / 3, y: b.y))
                    }
                }
                .stroke(Theme.fg, style: StrokeStyle(lineWidth: 1.75, lineCap: .round, lineJoin: .round))
            }
        }
    }
}

/// R17EqSwitched: when playback moves to a device with its own curve, a glass pill names it and its preset, with
/// the curve and Edit. Dark glass in either appearance (it sits over the cover).
struct EqSwitchedBanner: View {
    @Environment(Accent.self) private var accent
    let curve: Equalizer.Curve
    let edit: () -> Void
    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: curve.kind.symbol).font(.system(size: 22)).frame(width: 40, height: 40)
                .background(Circle().fill(Color.white.opacity(0.12)))
            VStack(alignment: .leading, spacing: 0) {
                Text(curve.name).font(.subheadline.weight(.semibold))
                Text("Equalizer: \(curve.preset.rawValue)").font(.footnote).foregroundStyle(EqColor.secondary(accent))
            }
            // Larger Text: truncate rather than push the card past the screen.
            .lineLimit(1).frame(maxWidth: .infinity, alignment: .leading)
            Sparkline(gains: curve.gains).frame(width: 56, height: 24).accessibilityHidden(true)
            Button(action: edit) {
                Text("Edit").font(.subheadline.weight(.semibold)).padding(.horizontal, 16).padding(.vertical, 4).frame(minHeight: 40)
                    .background(Capsule().fill(Color.white.opacity(0.14)))
            }
            .buttonStyle(PressStyle())
            .padding(.leading, 4)
            .accessibilityLabel("Edit equalizer for \(curve.name)")
        }
        .foregroundStyle(Color(UIColor(hex: 0xEEF2F6)))
        .padding(.horizontal, 8).padding(.vertical, 6).frame(minHeight: 56)
        .background(Capsule().fill(.ultraThinMaterial).overlay(Capsule().fill(Color(UIColor(hex: 0x1E242C, alpha: 0.78)))))
        .overlay(Capsule().strokeBorder(Color.white.opacity(0.1)))
        .shadow(color: .black.opacity(0.4), radius: 20, y: 16)
        .environment(\.colorScheme, .dark)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Now playing through \(curve.name), equalizer \(curve.preset.rawValue)")
    }
}

/// R17EqPreampManual: a 6pt track with a 24pt thumb, −12 to 0 dB in 0.5 dB steps.
private struct PreampSlider: View {
    @Environment(Accent.self) private var accent
    let value: Double
    let set: (Double) -> Void
    var body: some View {
        GeometryReader { g in
            // The track runs the full width; the thumb hangs 12pt past each end.
            let w = g.size.width
            let x = CGFloat((value + 12) / 12) * w
            ZStack(alignment: .leading) {
                Capsule().fill(EqColor.grid.opacity(2)).frame(height: 6)
                Capsule().fill(accent.coral).frame(width: max(0, x), height: 6)
                Circle().fill(Color(UIColor(hex: 0xF4F6F8))).frame(width: 24, height: 24).shadow(color: .black.opacity(0.3), radius: 3, y: 2)
                    .offset(x: x - 12)
            }
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0).onChanged { v in
                let f = min(1, max(0, v.location.x / w))
                set(((Double(f) * 12 - 12) * 2).rounded() / 2)
            })
        }
        .frame(height: 44)
        .accessibilityElement()
        .accessibilityAdjustableAction { d in set(min(0, max(-12, value + (d == .increment ? 0.5 : -0.5)))) }
    }
}
