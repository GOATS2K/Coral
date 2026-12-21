import AppIntents
import os

/// Stop in the expanded Island and on the Lock Screen: cancels what is left of the queue (Downloads.stopQueue).
///
/// It lives in this framework so the app and the widget share one type. Compiled into both (as before), the button
/// carried the widget's copy (CoralWidgets.StopDownloadsIntent) and iOS ran that one, where `stop` is nil: Stop did
/// nothing until Coral came to the foreground. With one type, iOS runs it in the app, in the background.
public struct StopDownloadsIntent: LiveActivityIntent {
    public static let title: LocalizedStringResource = "Stop downloads"
    /// Set by the app at launch. Awaited, so the activity has ended before iOS suspends the app again.
    @MainActor public static var stop: (@MainActor @Sendable () async -> Void)?
    public init() {}
    /// This framework does not see the app's `Log`, so it has its own logger in the same category.
    private static let log = Logger(subsystem: "app.coral.ios", category: "downloads")
    public func perform() async throws -> some IntentResult {
        let stop = await Self.stop
        let bundle = Bundle.main.bundleIdentifier ?? "?"
        Self.log.info("Stop intent in \(bundle, privacy: .public), handler \(stop == nil ? "missing" : "set", privacy: .public)")
        await stop?()
        return .result()
    }
}

/// Lets the app and the widget include this framework's intents in their App Intents metadata.
public struct CoralIntentsPackage: AppIntentsPackage {}
