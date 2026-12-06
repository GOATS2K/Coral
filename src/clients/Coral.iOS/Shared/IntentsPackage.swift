import AppIntents
import CoralIntents

/// The app's and the widget's App Intents include CoralIntents' (StopDownloadsIntent).
struct CoralAppIntentsPackage: AppIntentsPackage {
    static var includedPackages: [any AppIntentsPackage.Type] { [CoralIntentsPackage.self] }
}
