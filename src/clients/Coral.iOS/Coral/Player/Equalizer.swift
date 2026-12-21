import AVFoundation
import Foundation
import Observation

/// Equalizer: one 10-band curve per output device, so AirPods, the car and the iPhone speaker each keep their
/// own. The curve of whatever iOS is playing through is applied through mpv's audio filters (FFmpeg `equalizer`
/// peaking bands plus a `volume` preamp), and swaps in when the route changes.
@MainActor @Observable
final class Equalizer {
    static let bands: [Double] = [31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000]
    static let range = -12.0...12.0

    enum Kind: String, Codable {
        case headphones, car, speaker, phone
        var symbol: String {
            switch self {
            case .headphones: "headphones"
            case .car: "car"
            case .speaker: "hifispeaker"
            case .phone: "iphone"
            }
        }
    }

    enum Preset: String, Codable, CaseIterable {
        case custom = "Custom", flat = "Flat", bass = "Bass", warm = "Warm", vocal = "Vocal", bright = "Bright"
        /// Approximate shapes; there are no exact values.
        var gains: [Double]? {
            switch self {
            case .custom: nil
            case .flat: Array(repeating: 0, count: 10)
            case .bass: [6, 5, 3.5, 2, 0.5, 0, 0, 0, 0, 0]
            case .warm: [2, 2, 1.5, 1, 0, -0.5, -1, -1.5, -2, -2.5]
            case .vocal: [-2, -1.5, -0.5, 1, 2.5, 3, 2.5, 1, 0, -1]
            case .bright: [0, 0, 0, 0, 0, 0.5, 1.5, 3, 4, 4.5]
            }
        }
    }

    struct Curve: Codable, Equatable {
        var name: String
        var kind: Kind
        var on = true
        var gains: [Double] = Array(repeating: 0, count: 10)
        /// The preset last picked; editing a band turns it into Custom.
        var preset: Preset = .flat
        var custom: [Double] = Array(repeating: 0, count: 10)
        var autoPreamp = true
        var manualPreamp = 0.0

        /// Auto: lowered by the biggest boost, so nothing clips.
        var preamp: Double { autoPreamp ? -max(0, gains.max() ?? 0) : manualPreamp }
        /// Manual preamp: how far the biggest boost can still push peaks over 0 dB.
        var headroomShortfall: Double { max(0, (gains.max() ?? 0) + manualPreamp) }
        var summary: String { on ? preset.rawValue : "Off" }
    }

    /// Every device seen, keyed by its route uid.
    private(set) var curves: [String: Curve]
    /// The device iOS is playing through now.
    private(set) var current: String = ""
    /// Set when playback moves to a device whose equalizer is on; the banner clears it.
    var announced: String?
    @ObservationIgnored var apply: ((String) -> Void)?
    @ObservationIgnored private var routeObserver: (any NSObjectProtocol)?

    init() {
        curves = (UserDefaults.standard.data(forKey: "equalizer").flatMap { try? JSONDecoder().decode([String: Curve].self, from: $0) }) ?? [:]
        routeChanged()
        routeObserver = NotificationCenter.default.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] _ in
            // queue: .main, so this runs on the main thread.
            MainActor.assumeIsolated { self?.routeChanged() }
        }
    }

    isolated deinit {
        if let routeObserver { NotificationCenter.default.removeObserver(routeObserver) }
    }

    var currentCurve: Curve? { curves[current] }
    var others: [(id: String, curve: Curve)] {
        curves.filter { $0.key != current }.map { ($0.key, $0.value) }.sorted { $0.curve.name < $1.curve.name }
    }

    func update(_ id: String, _ change: (inout Curve) -> Void) {
        guard var c = curves[id] else { return }
        change(&c)
        curves[id] = c
        save()
        if id == current { apply?(filter) }
    }

    func setBand(_ id: String, _ i: Int, _ gain: Double) {
        update(id) { c in
            c.gains[i] = min(Self.range.upperBound, max(Self.range.lowerBound, (gain * 2).rounded() / 2))
            c.preset = .custom
            c.custom = c.gains
        }
    }

    func choose(_ id: String, _ p: Preset) {
        update(id) { c in
            c.preset = p
            c.gains = p.gains ?? c.custom
        }
    }

    func reset(_ id: String) {
        update(id) { c in
            c.gains = Array(repeating: 0, count: 10); c.custom = c.gains; c.preset = .flat
            c.autoPreamp = true; c.manualPreamp = 0
        }
    }

    /// mpv's `af` value for the current device: empty when its equalizer is off.
    var filter: String {
        guard let c = currentCurve, c.on else { return "" }
        let bands = zip(Self.bands, c.gains).filter { $0.1 != 0 }
            .map { "equalizer=f=\(Int($0.0)):t=o:w=1:g=\(String(format: "%.1f", $0.1))" }
        let chain = bands + (c.preamp != 0 ? ["volume=volume=\(String(format: "%.1f", c.preamp))dB"] : [])
        return chain.isEmpty ? "" : "lavfi=[\(chain.joined(separator: ","))]"
    }

    private func routeChanged() {
        guard let out = AVAudioSession.sharedInstance().currentRoute.outputs.first else { return }
        let kind: Kind = switch out.portType {
        case .headphones, .bluetoothA2DP, .bluetoothLE, .bluetoothHFP, .usbAudio: .headphones
        case .carAudio: .car
        case .airPlay, .HDMI, .lineOut: .speaker
        default: .phone
        }
        let id = kind == .phone ? "iphone-speaker" : out.uid
        if curves[id] == nil {
            curves[id] = Curve(name: kind == .phone ? "iPhone speaker" : out.portName, kind: kind)
            save()
        }
        guard id != current else { return }
        if !current.isEmpty, curves[id]?.on == true { announced = id }
        current = id
        apply?(filter)
    }

    private func save() {
        if let data = try? JSONEncoder().encode(curves) { UserDefaults.standard.set(data, forKey: "equalizer") }
    }
}
