import SwiftUI

// The volume panel (tasks 307 and 309): while this iPhone controls another device that has a volume, a press on the
// volume buttons changes that device's volume and shows this panel (VolumeKeys.swift catches the presses).
//
// - The Play on menu's card (radius 16, the thin material with #FAFBFC .86 on light and #1E242C .72 on dark, a
//   hairline, the menu's shadow), 300pt wide, centred, 8pt under the safe area. Over Now playing it covers the top circles while it shows.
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
    var focused: AccessibilityFocusState<Bool>.Binding?
    /// A change on the slider: the value, and whether to send it now (VolumeSlider's `change`).
    let change: (Double, Bool) -> Void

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
                             fill: ink, label: "Volume on \(name)", focused: focused, change: change)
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

/// The panel over the whole app, while a volume button press shows it: 8pt under the safe area, in over 250 ms, out
/// 2 s after the last press or slider change. A swipe up closes it.
struct VolumePanelOverlay: View {
    @Environment(RemoteControl.self) private var remote
    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @AccessibilityFocusState private var focused: Bool

    var body: some View {
        ZStack(alignment: .top) {
            if remote.volumePanelShown, let device = remote.playingOn, let volume = remote.shownVolume {
                VolumePanelCard(name: device.name, kind: device.kind, volume: volume, focused: $focused) { v, send in
                    remote.changeVolume(v, send: send)
                    remote.showVolumePanel()
                }
                .padding(.top, 8)
                .simultaneousGesture(DragGesture(minimumDistance: 12).onEnded { d in
                    if d.translation.height < -20, abs(d.translation.height) > abs(d.translation.width) { remote.hideVolumePanel() }
                })
                .transition(.volumePanel(reduceMotion: reduceMotion))
                .onAppear {
                    // The first press of a run is announced.
                    let percent = Int((min(1, max(0, volume)) * 100).rounded())
                    UIAccessibility.post(notification: .announcement, argument: "Volume on \(device.name), \(percent) percent")
                }
            }
        }
        .animation(remote.volumePanelShown ? (reduceMotion ? .easeInOut(duration: 0.2) : .easeInOut(duration: 0.25))
                                           : (reduceMotion ? .easeInOut(duration: 0.2) : .easeInOut(duration: 0.3)),
                   value: remote.volumePanelShown)
        .onChange(of: focused) { _, on in remote.pinVolumePanel(on) }
    }
}

#if DEBUG
/// The design's cases. The #Previews below use them, and so does the launch argument `-design-volume-panel <n>`,
/// which shows case n full screen on the simulator for screenshots (`-design-volume-panel play` shows the panel
/// coming and going).
enum VolumePanelDesign {
    struct Case { let title: String; let volume: Double; var behind = VolumePanelPreview.Behind.page
        var name = "Living room"; var kind = HubDeviceKind.Desktop; var scheme = ColorScheme.dark }
    static let cases: [Case] = [
        Case(title: "page-50-dark", volume: 0.5),
        Case(title: "page-50-light", volume: 0.5, scheme: .light),
        Case(title: "nowplaying-50-dark", volume: 0.5, behind: .nowPlaying),
        Case(title: "nowplaying-50-light", volume: 0.5, behind: .nowPlaying, scheme: .light),
        Case(title: "page-0-dark", volume: 0),
        Case(title: "page-0-light", volume: 0, scheme: .light),
        Case(title: "page-100-long-dark", volume: 1, name: "Kitchen speaker by the window", kind: .Web),
        Case(title: "page-100-long-light", volume: 1, name: "Kitchen speaker by the window", kind: .Web, scheme: .light),
        Case(title: "nowplaying-0-dark", volume: 0, behind: .nowPlaying),
        Case(title: "nowplaying-100-light", volume: 1, behind: .nowPlaying, scheme: .light),
    ]

    /// Still frames of how it comes and goes (progress of the move and fade, the volume): before the press, halfway
    /// in (125 ms), in at 50%, two more presses (62%), halfway out (150 ms into the 300 ms fade, 2 s after the last).
    struct Frame { let progress: Double; let volume: Double }
    static let frames = [Frame(progress: 0, volume: 0.5), Frame(progress: 0.5, volume: 0.5), Frame(progress: 1, volume: 0.5),
                         Frame(progress: 1, volume: 0.625), Frame(progress: 0.5, volume: 0.625)]

    /// The view for the launch argument, or nil without it.
    static var launched: AnyView? {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "-design-volume-panel"), i + 1 < args.count else { return nil }
        if args[i + 1] == "play" { return AnyView(VolumePanelComesAndGoes()) }
        if args[i + 1].hasPrefix("frame"), let n = Int(args[i + 1].dropFirst(5)), frames.indices.contains(n) {
            return AnyView(VolumePanelFrame(frame: frames[n]))
        }
        guard let n = Int(args[i + 1]), cases.indices.contains(n) else { return nil }
        return AnyView(view(cases[n]))
    }

    static func view(_ c: Case) -> some View {
        VolumePanelPreview(volume: c.volume, behind: c.behind, name: c.name, kind: c.kind)
            .preferredColorScheme(c.scheme)
    }
}

/// Fake data for the design: the panel at a volume, over a library page or over Now playing.
struct VolumePanelPreview: View {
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
            VolumePanelCard(name: name, kind: kind, volume: volume) { v, _ in volume = v }
                .padding(.top, 8)
        }
        .environment(accent)
    }
}

/// How the panel comes and goes: in on a press, two more presses, out 2 s after the last one, then again.
private struct VolumePanelComesAndGoes: View {
    @State private var accent = Accent()
    @State private var shown = false
    @State private var volume = 0.5

    var body: some View {
        ZStack(alignment: .top) {
            FakePage()
            if shown {
                VolumePanelCard(name: "Living room", kind: .Desktop, volume: volume) { v, _ in volume = v }
                    .padding(.top, 8)
                    .transition(.volumePanel(reduceMotion: false))
            }
        }
        .environment(accent)
        .preferredColorScheme(.dark)
        .task {
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(1))
                withAnimation(.easeInOut(duration: 0.25)) { shown = true }
                for _ in 0..<2 {
                    try? await Task.sleep(for: .milliseconds(400))
                    withAnimation(.easeOut(duration: 0.15)) { volume += 1.0 / 16 }
                }
                try? await Task.sleep(for: .seconds(2))
                withAnimation(.easeInOut(duration: 0.3)) { shown = false }
                try? await Task.sleep(for: .milliseconds(400))
                volume = 0.5
            }
        }
    }
}

/// One still frame of the transition, drawn with the transition's own values (12pt up, faded).
private struct VolumePanelFrame: View {
    @State private var accent = Accent()
    let frame: VolumePanelDesign.Frame
    var body: some View {
        ZStack(alignment: .top) {
            FakePage()
            VolumePanelCard(name: "Living room", kind: .Desktop, volume: frame.volume) { _, _ in }
                .padding(.top, 8)
                .offset(y: -12 * (1 - frame.progress))
                .opacity(frame.progress)
        }
        .environment(accent)
        .preferredColorScheme(.dark)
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
                    ScrollView(.horizontal) { HStack(spacing: 12) {
                        ForEach(0..<3, id: \.self) { i in
                            RoundedRectangle(cornerRadius: 12)
                                .fill(LinearGradient(colors: i % 2 == 0 ? [Color(UIColor(hex: 0x7A4B44)), Color(UIColor(hex: 0x2C3440))]
                                                                     : [Color(UIColor(hex: 0x3F5F7A)), Color(UIColor(hex: 0x1B2230))],
                                                     startPoint: .topLeading, endPoint: .bottomTrailing))
                                .frame(width: 171, height: 171)
                        }
                    } }
                    .scrollDisabled(true).scrollIndicators(.hidden)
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
            // Close, Play on (the device's glyph) and More options over the art, as on Now playing.
            HStack(spacing: 8) {
                OverArtIcon(symbol: "chevron.down")
                Spacer()
                OverArtIcon(symbol: "desktopcomputer")
                OverArtIcon(symbol: "ellipsis")
            }
            .padding(.horizontal, 16).padding(.top, 6)
        }
        .modifier(StatusBarScheme(scheme: .dark))
    }
}

#Preview("Page 50%") { VolumePanelDesign.view(VolumePanelDesign.cases[0]) }
#Preview("Page 50% light") { VolumePanelDesign.view(VolumePanelDesign.cases[1]) }
#Preview("Now playing 50%") { VolumePanelDesign.view(VolumePanelDesign.cases[2]) }
#Preview("Now playing 50% light") { VolumePanelDesign.view(VolumePanelDesign.cases[3]) }
#Preview("0%") { VolumePanelDesign.view(VolumePanelDesign.cases[4]) }
#Preview("0% light") { VolumePanelDesign.view(VolumePanelDesign.cases[5]) }
#Preview("100%, long name") { VolumePanelDesign.view(VolumePanelDesign.cases[6]) }
#Preview("100%, long name light") { VolumePanelDesign.view(VolumePanelDesign.cases[7]) }
#Preview("Now playing 0%") { VolumePanelDesign.view(VolumePanelDesign.cases[8]) }
#Preview("Now playing 100% light") { VolumePanelDesign.view(VolumePanelDesign.cases[9]) }
#Preview("Comes and goes") { VolumePanelComesAndGoes() }
#endif
