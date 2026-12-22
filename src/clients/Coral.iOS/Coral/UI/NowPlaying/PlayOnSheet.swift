import AVFoundation
import AVKit
import SwiftUI

// MARK: Play on

enum PlayOn {
    /// The AirPlay output the audio is routed to, or nil while it plays on this iPhone (or its headphones).
    static func elsewhere() -> String? {
        AVAudioSession.sharedInstance().currentRoute.outputs.first { $0.portType == .airPlay }?.portName
    }
}

/// The devices glyph: a phone with a speaker cone beside a narrow speaker.
struct DevicesGlyph: Shape {
    func path(in r: CGRect) -> Path {
        let s = r.width / 24
        func p(_ x: CGFloat, _ y: CGFloat) -> CGPoint { CGPoint(x: r.minX + x * s, y: r.minY + y * s) }
        var path = Path()
        path.addRoundedRect(in: CGRect(origin: p(3, 3.5), size: CGSize(width: 11 * s, height: 17 * s)), cornerSize: CGSize(width: 2.5 * s, height: 2.5 * s))
        path.addEllipse(in: CGRect(origin: p(8.5 - 2.6, 14 - 2.6), size: CGSize(width: 5.2 * s, height: 5.2 * s)))
        path.move(to: p(8.5, 7.5)); path.addLine(to: p(8.5, 7.5))
        path.addRoundedRect(in: CGRect(origin: p(16.5, 8), size: CGSize(width: 5 * s, height: 12.5 * s)), cornerSize: CGSize(width: 1.5 * s, height: 1.5 * s))
        return path.strokedPath(StrokeStyle(lineWidth: 1.75 * s, lineCap: .round, lineJoin: .round))
    }
}

/// The SF Symbol for a kind of Coral device (phone, desktop, browser, tablet).
func deviceSymbol(_ kind: HubDeviceKind) -> String {
    switch kind {
    case .Phone: "iphone"
    case .Tablet: "ipad"
    case .Desktop: "display"
    case .Web: "globe"
    }
}

/// Where the music plays, as a sheet sized to its list: This iPhone, the user's other Coral devices that are online
/// (offline ones aren't listed), then AirPlay & Bluetooth, which opens the system route picker. A device being
/// switched to shows a spinner; the playing one, a tick and, if it has one, its volume.
struct PlayOnSheet: View {
    @Environment(Accent.self) private var accent
    @Environment(RemoteControl.self) private var remote
    @Environment(\.colorScheme) private var scheme
    @State private var height: CGFloat = 340

    private var light: Bool { scheme == .light }
    private var ink: Color { light ? Color(UIColor(hex: 0x111821)) : Color(UIColor(hex: 0xEEF2F6)) }
    private var secondary: Color { light ? Color(UIColor(hex: 0x4F5A67)) : accent.secondary }
    private var hairline: Color { light ? Color(UIColor(hex: 0x111821)).opacity(0.056) : Color.white.opacity(0.08) }

    var body: some View {
        VStack(spacing: 0) {
            Text("Play on").font(.headline).frame(maxWidth: .infinity).padding(.top, 22).padding(.bottom, 14)
                .accessibilityAddTraits(.isHeader).accessibilityIdentifier("play-on-title")
            let rows = remote.rows
            ForEach(Array(rows.enumerated()), id: \.element.id) { i, row in
                if i > 0 { hairline.frame(height: 1) }
                deviceRow(row)
                if row.active, row.supportsVolume, let v = remote.shownVolume { volumeRow(v, name: row.name) }
            }
            if remote.noOtherDevices, remote.connected {
                hairline.frame(height: 1)
                // Alone: 15/20, lined up with the device names, not tappable.
                Text("Open Coral on another device to play there.").font(.subheadline).foregroundStyle(secondary)
                    .fixedSize(horizontal: false, vertical: true)
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding(.leading, 48).padding(.trailing, 16).padding(.top, 11).padding(.bottom, 13)
            }
            hairline.frame(height: 1)
            HStack(spacing: 12) {
                Image(systemName: "airplay.video").font(.system(size: 17)).frame(width: 20)
                Text("AirPlay & Bluetooth").font(.callout).lineLimit(1)
                Spacer(minLength: 8)
                Image(systemName: "chevron.right").font(.system(size: 14, weight: .medium)).foregroundStyle(secondary)
            }
            .padding(.horizontal, 16).frame(height: 46)
            // The system draws the list: an invisible route picker takes the tap.
            .overlay { RoutePicker().accessibilityLabel("AirPlay & Bluetooth") }
        }
        .foregroundStyle(ink)
        .fixedSize(horizontal: false, vertical: true)
        // The sheet is as tall as its list.
        .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { height = $0 + 8 }
        .frame(maxHeight: .infinity, alignment: .top)
        .presentationDetents([.height(height)])
        .presentationDragIndicator(.visible)
    }

    private func deviceRow(_ row: RemoteControl.Row) -> some View {
        Button { remote.playOn(row.id) } label: {
            HStack(spacing: 12) {
                Image(systemName: deviceSymbol(row.kind)).font(.system(size: 17)).frame(width: 20)
                Text(row.name).font(.callout).lineLimit(1)
                Spacer(minLength: 8)
                if row.connecting {
                    Spinner(ring: accent.pageCoral.opacity(0.25), head: accent.pageCoral, diameter: 13.3, line: 2)
                        .frame(width: 20, height: 20)
                        .accessibilityLabel("Connecting to \(row.name)")
                } else if row.active {
                    Image(systemName: "checkmark").font(.system(size: 15, weight: .bold)).foregroundStyle(accent.pageCoral)
                }
            }
            .padding(.horizontal, 16).frame(height: 46).contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
        .accessibilityAddTraits(row.active ? .isSelected : [])
    }

    /// Under the playing device, its volume (only for devices that have one).
    private func volumeRow(_ v: Double, name: String) -> some View {
        HStack(spacing: 10) {
            Image(systemName: "speaker.fill").font(.system(size: 10))
            VolumeSlider(value: v, track: light ? Color(UIColor(hex: 0x111821)).opacity(0.126) : Color.white.opacity(0.18), fill: ink) {
                remote.changeVolume($0, send: $1)
            }
            Image(systemName: "speaker.wave.2.fill").font(.system(size: 12))
        }
        .foregroundStyle(secondary)
        .padding(.leading, 48).padding(.trailing, 16).frame(height: 46)
        .accessibilityElement(children: .contain)
        .accessibilityLabel("Volume on \(name)")
    }
}

/// The volume slider: a 4pt track, the filled part in ink, a 20pt white knob. Sends changes while dragging (at most
/// ten a second) and on release. Play on's volume row uses it.
/// `value` is the shown volume, and every change goes to `change(value, send)`: RemoteControl holds it (#306's hold)
/// and sends it when `send` is true.
struct VolumeSlider: View {
    let value: Double
    let track: Color
    let fill: Color
    var label = "Volume"
    var focused: AccessibilityFocusState<Bool>.Binding?
    let change: (Double, Bool) -> Void
    @State private var sent = Date.distantPast
    @State private var last: Double?

    var body: some View {
        let v = value
        GeometryReader { g in
            ZStack(alignment: .leading) {
                Capsule().fill(track).frame(height: 4)
                Capsule().fill(fill).frame(width: max(0, g.size.width * v), height: 4)
                Circle().fill(.white).frame(width: 20, height: 20).shadow(color: .black.opacity(0.35), radius: 2, y: 1)
                    .offset(x: g.size.width * v - 10)
            }
            .frame(maxHeight: .infinity)
            .contentShape(Rectangle())
            .gesture(DragGesture(minimumDistance: 0).onChanged { d in
                let x = min(1, max(0, d.location.x / max(1, g.size.width)))
                last = x
                let send = Date().timeIntervalSince(sent) > 0.1
                if send { sent = Date() }
                change(x, send)
            }.onEnded { _ in
                if let x = last { change(x, true) }
                last = nil
            })
        }
        .frame(height: 22)
        .accessibilityElement()
        .accessibilityLabel(label)
        .accessibilityValue("\(Int((v * 100).rounded())) percent")
        .accessibilityAdjustableAction { dir in
            change(min(1, max(0, v + (dir == .increment ? 0.1 : -0.1))), true)
        }
        .modifier(OptionalAccessibilityFocus(focused: focused))
    }
}

/// `.accessibilityFocused` when there is a binding.
private struct OptionalAccessibilityFocus: ViewModifier {
    let focused: AccessibilityFocusState<Bool>.Binding?
    func body(content: Content) -> some View {
        if let focused { content.accessibilityFocused(focused) } else { content }
    }
}

/// AVRoutePickerView with its own glyph hidden, so a row can look like the menu and still open the system picker.
private struct RoutePicker: UIViewRepresentable {
    func makeUIView(context: Context) -> AVRoutePickerView {
        let v = AVRoutePickerView()
        v.tintColor = .clear
        v.activeTintColor = .clear
        v.prioritizesVideoDevices = false
        return v
    }
    func updateUIView(_ uiView: AVRoutePickerView, context: Context) {}
}
