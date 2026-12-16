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
/// Fake data for the design: the panel at a volume, over a library page or over Now playing.
private struct VolumePanelPreview: View {
    enum Behind { case page, nowPlaying }
    @State private var accent = Accent()
    @State var volume: Double
    var behind = Behind.page
    var name = "Living room"
    var kind = HubDeviceKind.Desktop

    var body: some View {
        ZStack(alignment: .top) {
            switch behind {
            case .page: FakePage()
            case .nowPlaying: FakeNowPlaying()
            }
            VolumePanelCard(name: name, kind: kind, volume: volume) { volume = $0 }
                .padding(.top, 8)
        }
        .environment(accent)
    }
}

/// Home with two rails of blank covers on the ground and the dot grid.
private struct FakePage: View {
    var body: some View {
        ZStack(alignment: .topLeading) {
            Theme.ground.ignoresSafeArea()
            DotGrid(paused: true).ignoresSafeArea()
            VStack(alignment: .leading, spacing: 0) {
                Text("Home").font(.largeTitle.bold()).tracking(-0.7).padding(.top, 44)
                ForEach(["Recently added", "Not played yet"], id: \.self) { title in
                    Text(title).font(.title2.bold()).padding(.top, 16).padding(.bottom, 12)
                    HStack(spacing: 12) {
                        ForEach(0..<3, id: \.self) { i in
                            RoundedRectangle(cornerRadius: 12)
                                .fill(LinearGradient(colors: i % 2 == 0 ? [Color(UIColor(hex: 0x7A4B44)), Color(UIColor(hex: 0x2C3440))]
                                                                     : [Color(UIColor(hex: 0x3F5F7A)), Color(UIColor(hex: 0x1B2230))],
                                                     startPoint: .topLeading, endPoint: .bottomTrailing))
                                .frame(width: 171, height: 171)
                        }
                    }
                }
            }
            .padding(.leading, 16)
        }
    }
}

/// Now playing: a full-bleed cover with the top scrim, the title and artist, on a wash.
private struct FakeNowPlaying: View {
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        ZStack(alignment: .top) {
            Theme.ground.ignoresSafeArea()
            VStack(alignment: .leading, spacing: 0) {
                LinearGradient(colors: [Color(UIColor(hex: 0xD8775F)), Color(UIColor(hex: 0x6B2F3D)), Color(UIColor(hex: 0x20141C))],
                               startPoint: .topLeading, endPoint: .bottomTrailing)
                    .aspectRatio(1, contentMode: .fit)
                    .overlay(alignment: .top) {
                        LinearGradient(colors: [.black.opacity(0.66), .black.opacity(0.46), .black.opacity(0.18), .clear],
                                       startPoint: .top, endPoint: .bottom).frame(height: 170)
                    }
                VStack(alignment: .leading, spacing: 2) {
                    Text("Midnight Drive").font(.title.bold())
                    Text("Lenzman").font(.title3).foregroundStyle(Theme.dim)
                }
                .padding(.horizontal, 16).padding(.top, 24)
                Spacer()
            }
            .ignoresSafeArea(edges: .top)
        }
    }
}

#Preview("Page 50%") { VolumePanelPreview(volume: 0.5) }
#Preview("Page 50% light") { VolumePanelPreview(volume: 0.5).preferredColorScheme(.light) }
#Preview("Now playing 50%") { VolumePanelPreview(volume: 0.5, behind: .nowPlaying) }
#Preview("Now playing 50% light") { VolumePanelPreview(volume: 0.5, behind: .nowPlaying).preferredColorScheme(.light) }
#Preview("0%") { VolumePanelPreview(volume: 0) }
#Preview("0% light") { VolumePanelPreview(volume: 0).preferredColorScheme(.light) }
#Preview("100%, long name") { VolumePanelPreview(volume: 1, name: "Kitchen speaker by the window", kind: .Web) }
#Preview("100%, long name light") { VolumePanelPreview(volume: 1, name: "Kitchen speaker by the window", kind: .Web).preferredColorScheme(.light) }
#endif
