import os
import QuartzCore

/// The app's loggers: subsystem `app.coral.ios`, one category per area. Read them with
/// `log stream --level debug --predicate 'subsystem == "app.coral.ios"'`.
/// Never log a token, the hub URL (it carries the token) or a signed link (`PlayLog.strip` removes the signature).
enum Log {
    static let player = Logger(subsystem: "app.coral.ios", category: "player")
    static let downloads = Logger(subsystem: "app.coral.ios", category: "downloads")
    static let hub = Logger(subsystem: "app.coral.ios", category: "hub")
    static let auth = Logger(subsystem: "app.coral.ios", category: "auth")
    static let network = Logger(subsystem: "app.coral.ios", category: "network")
    static let library = Logger(subsystem: "app.coral.ios", category: "library")
    static let ui = Logger(subsystem: "app.coral.ios", category: "ui")
}

/// Track-change timing in DEBUG builds: each mark logs the milliseconds since the last `reset`.
@MainActor enum TrackTiming {
    #if DEBUG
    private static var start = CACurrentMediaTime()
    #endif

    static func mark(_ s: @autoclosure () -> String, reset: Bool = false) {
        #if DEBUG
        if reset { start = CACurrentMediaTime() }
        let ms = (CACurrentMediaTime() - start) * 1000
        let line = s()
        Log.player.debug("\(ms, format: .fixed(precision: 1)) ms \(line, privacy: .public)")
        #endif
    }
}
