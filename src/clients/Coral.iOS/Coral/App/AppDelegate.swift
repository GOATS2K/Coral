import UIKit

/// iOS launches or wakes Coral for the download session's events (a file finished while Coral was suspended or
/// closed). The session is made at once, so it reconnects and its delegate gets the events; `Downloads` calls the
/// completion handler once the files are recorded (`BackgroundEvents.finish`).
final class AppDelegate: NSObject, UIApplicationDelegate {
    func application(_ application: UIApplication, handleEventsForBackgroundURLSession identifier: String,
                     completionHandler: @escaping () -> Void) {
        guard identifier == DownloadSession.identifier else { completionHandler(); return }
        BackgroundEvents.handler = completionHandler
        _ = DownloadSession.shared
    }
}

/// The completion handler iOS gave for the session's events, kept until they are handled.
@MainActor
enum BackgroundEvents {
    static var handler: (() -> Void)?

    /// Tells iOS the events are handled, so it can suspend Coral again.
    static func finish() {
        let h = handler
        handler = nil
        h?()
    }
}
