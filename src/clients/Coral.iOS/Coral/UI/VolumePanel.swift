import SwiftUI

// The volume panel (task 307, design): while this iPhone controls another device that has a volume, a press on the
// volume buttons changes that device's volume and shows this panel. Design only: nothing shows it yet.
//
// - The Play on menu's card (radius 16, the thin material with #FAFBFC .86 on light and #1E242C .72 on dark, a
//   hairline, the menu's shadow), 300pt wide, centred, 8pt under the safe area. Over Now playing it sits over the art.
// - First line: the device glyph (17pt in a 20pt column), the name (callout, one line), the percent (footnote,
//   monospaced digits, secondary) at the end. Second line: Play on's volume row, lined up under the name.
// - Comes: down 12pt and in over 250 ms (the default ease). Goes: 2 s after the last press or the end of a drag, out
//   over 300 ms. A drag or a touch keeps it. A swipe up closes it. Reduce Motion: a 200 ms crossfade.
// - VoiceOver: the first press announces "Volume on <device>, 50 percent". The slider reads "Volume on <device>",
//   "50 percent", and stays while VoiceOver is on it.
struct VolumePanelCard: View {
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let name: String
    let kind: HubDeviceKind
    let volume: Double
    let set: (Double) -> Void

    private var light: Bool { scheme == .light }
    private var ink: Color { light ? Color(UIColor(hex: 0x111821)) : Color(UIColor(hex: 0xEEF2F6)) }
    private var secondary: Color { light ? Color(UIColor(hex: 0x4F5A67)) : accent.secondary }
    private var hairline: Color { light ? Color(UIColor(hex: 0x111821)).opacity(0.056) : Color.white.opacity(0.08) }
    private var percent: Int { Int((min(1, max(0, volume)) * 100).rounded()) }

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Image(systemName: deviceSymbol(kind)).font(.system(size: 17)).frame(width: 20)
                Text(name).font(.callout).lineLimit(1)
                Spacer(minLength: 8)
                Text("\(percent)%").font(.footnote.monospacedDigit()).foregroundStyle(secondary)
            }
            .frame(height: 44)
            .accessibilityHidden(true)
            HStack(spacing: 10) {
                Image(systemName: "speaker.fill").font(.system(size: 10))
                VolumeSlider(value: volume, track: light ? Color(UIColor(hex: 0x111821)).opacity(0.126) : Color.white.opacity(0.18),
                             fill: ink, label: "Volume on \(name)", set: set)
                Image(systemName: "speaker.wave.2.fill").font(.system(size: 12))
            }
            .foregroundStyle(secondary)
            .padding(.leading, 32).frame(height: 40)
            .padding(.bottom, 4)
        }
        .padding(.horizontal, 16)
        .frame(width: 300)
        .foregroundStyle(ink)
        .background {
            let shape = RoundedRectangle(cornerRadius: 16, style: .continuous)
            shape.fill(.ultraThinMaterial)
                .overlay(shape.fill(light ? Color(UIColor(hex: 0xFAFBFC)).opacity(0.86) : Color(UIColor(hex: 0x1E242C)).opacity(0.72)))
                .overlay(shape.strokeBorder(hairline))
                .shadow(color: .black.opacity(0.45), radius: 30, y: 24)
        }
        .accessibilityElement(children: .contain)
    }
}

/// How the panel comes and goes, for the previews and the build: in from the top, out by itself.
extension AnyTransition {
    static func volumePanel(reduceMotion: Bool) -> AnyTransition {
        reduceMotion ? .opacity : .offset(y: -12).combined(with: .opacity)
    }
}

#if DEBUG
/// Fake data for the design: the panel at a volume, over a plain page.
private struct VolumePanelPreview: View {
    @State private var accent = Accent()
    @State var volume: Double
    var name = "Living room"
    var kind = HubDeviceKind.Desktop

    var body: some View {
        ZStack(alignment: .top) {
            Theme.ground.ignoresSafeArea()
            VolumePanelCard(name: name, kind: kind, volume: volume) { volume = $0 }
                .padding(.top, 8)
        }
        .environment(accent)
    }
}

#Preview("0%") { VolumePanelPreview(volume: 0) }
#Preview("50%") { VolumePanelPreview(volume: 0.5) }
#Preview("100%") { VolumePanelPreview(volume: 1) }
#Preview("Long name") { VolumePanelPreview(volume: 0.4375, name: "Kitchen speaker by the window", kind: .Web) }
#Preview("50% light") { VolumePanelPreview(volume: 0.5).preferredColorScheme(.light) }
#endif
