import SwiftUI

/// The server has no music: what is missing on this tab, and Add a music folder for admins.
struct EmptyLibrary: View {
    @Environment(AppModel.self) private var app
    /// The Albums or Artists page; nil: Home and the Library overview.
    let route: Route?

    var body: some View {
        let admin = app.role == .admin
        let (symbol, title) = switch route {
        case .albums: ("square.stack", "No albums yet")
        case .artists: ("person", "No artists yet")
        default: ("music.note", admin ? "Add your music" : "No music yet")
        }
        EmptyBlock(symbol: symbol, title: title) {
            if admin {
                EmptyBlockPill(title: "Add a music folder") {
                    app.nav.settingsOpensFolders = true; app.nav.accountOpen = true
                }
            } else {
                Text("Ask the server’s admin to add a music folder.").font(.subheadline).foregroundStyle(Theme.dim).padding(.top, 8)
            }
        }
    }
}

/// Runs `FirstScan` while its tab, or its Library page `route`, is on screen, with no other page or Settings over it,
/// Coral in front and the server in reach. (An album opened from Search shows in this tab: its page needs the server
/// first.)
struct FirstScanWatch: View {
    @Environment(AppModel.self) private var app
    @Environment(\.scenePhase) private var scenePhase
    let section: Section
    var route: Route? = nil

    var body: some View {
        let on = app.nav.tab == section && app.nav.path.last == route && !app.nav.accountOpen
            && scenePhase == .active && !app.reachability.offline
        Color.clear.accessibilityHidden(true).task(id: on) { if on { await app.firstScan.watch() } }
    }
}
