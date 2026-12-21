import SwiftUI

/// One tab's navigation stack. Each tab has its own object, so a push or pop on one tab is seen only by the views
/// that read that tab's stack.
@MainActor @Observable
final class TabPath {
    var routes: [Route] = []
}

extension EnvironmentValues {
    /// The tab a view is in, set by the tab's stack, so its pages read their own stack.
    @Entry var tabSection: Section = .home
}
