import AppIntents

/// Stop in the expanded Island and on the Lock Screen: cancels what is left of the queue (Downloads.stopQueue).
///
/// It lives in this framework so the app and the widget share one type. Compiled into both (as before), the button
/// carried the widget's copy (CoralWidgets.StopDownloadsIntent) and iOS ran that one, where `stop` is nil: Stop did
/// nothing until Coral came to the foreground (Overseer QA). With one type, iOS runs it in the app, in the background.
public struct StopDownloadsIntent: LiveActivityIntent {
    public static let title: LocalizedStringResource = "Stop downloads"
    /// Set by the app at launch. Awaited, so the activity has ended before iOS suspends the app again.
    @MainActor public static var stop: (@MainActor () async -> Void)?
    public init() {}
    public func perform() async throws -> some IntentResult {
        let stop = await Self.stop
        NSLog("[Downloads] Stop intent in %@, handler %@", Bundle.main.bundleIdentifier ?? "?", stop == nil ? "missing" : "set")
        await stop?()
        return .result()
    }
}

/// Lets the app and the widget include this framework's intents in their App Intents metadata.
public struct CoralIntentsPackage: AppIntentsPackage {}
