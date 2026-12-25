#if DEBUG
import UIKit

/// What the UI tests can't see on screen: the number of covers still loading (they wait on it before a screenshot), and
/// whether music plays. Only with CORAL_UITEST=1 in the launch environment (the UI tests set it). Both sit on 1 pt clear
/// views in a window of their own, so a sheet over the app doesn't hide them from the tests' accessibility tree. Nothing
/// on screen changes.
@MainActor
enum UITestProbe {
    static let enabled = ProcessInfo.processInfo.environment["CORAL_UITEST"] == "1"
    /// CORAL_UITEST_NOTICES=stay (every UI test on CoralUITestCase): a notice stays until it is tapped or the next one
    /// comes (NoticeStay). On a slow Mac, XCUITest's wait for the app to go idle can outlast a notice's few seconds.
    static let noticesStay = enabled && ProcessInfo.processInfo.environment["CORAL_UITEST_NOTICES"] == "stay"
    private static var window: UIWindow?
    private static let view: UIView = {
        let v = UIView(frame: CGRect(x: 0, y: 0, width: 1, height: 1))
        v.backgroundColor = .clear
        v.isAccessibilityElement = true
        v.accessibilityIdentifier = "uitest-covers"
        v.accessibilityLabel = "Covers loading"
        v.accessibilityValue = "0"
        return v
    }()
    /// "playing" while mpv has a file open and isn't paused, else "silent": a UI test can't hear.
    private final class AudioView: UIView {
        weak var player: Player?
        override var accessibilityValue: String? {
            get { player.map { !$0.idle && !$0.paused } == true ? "playing" : "silent" }
            set {}
        }
    }
    private static let audio: AudioView = {
        let v = AudioView(frame: CGRect(x: 0, y: 0, width: 1, height: 1))
        v.backgroundColor = .clear
        v.isAccessibilityElement = true
        v.accessibilityIdentifier = "uitest-audio"
        v.accessibilityLabel = "Audio"
        return v
    }()
    private static var coversLoading = 0 { didSet { view.accessibilityValue = "\(coversLoading)" } }

    /// Adds the probe's window to the app's scene, once. With CORAL_UITEST_ANIMATIONS=off (the UI tests' default) it
    /// also turns off UIKit's animations: pushes, sheets and menus appear at once, so XCUITest's wait for the app to go
    /// idle after each step is shorter. SwiftUI's own animations still run.
    static func install(_ player: Player) {
        audio.player = player
        if enabled, ProcessInfo.processInfo.environment["CORAL_UITEST_ANIMATIONS"] == "off" { UIView.setAnimationsEnabled(false) }
        guard enabled, window == nil,
              let scene = UIApplication.shared.connectedScenes.compactMap({ $0 as? UIWindowScene }).first else { return }
        let w = UIWindow(windowScene: scene)
        w.frame = CGRect(x: 0, y: 0, width: 1, height: 1)
        w.windowLevel = .alert + 1
        w.backgroundColor = .clear
        w.isUserInteractionEnabled = false
        w.addSubview(view)
        w.addSubview(audio)
        w.isHidden = false
        window = w
    }

    /// A cover starts loading. Call `coverLoaded()` when it is set.
    static func coverLoading() { if enabled { coversLoading += 1 } }
    static func coverLoaded() { if enabled { coversLoading = max(0, coversLoading - 1) } }
}
#endif
