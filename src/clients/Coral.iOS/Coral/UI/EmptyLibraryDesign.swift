import SwiftUI

#if DEBUG

/// The library tabs of a server with no music, on fake data: for admins, for other users, and during the first scan.
enum EmptyLibraryDesign {
    struct Board: View {
        let route: Route?
        @State private var app: AppModel
        @State private var player = Player()
        @State private var accent = Accent()

        /// With a `scan` the tab shows its line, else the empty page.
        init(_ route: Route? = nil, role: Components.Schemas.UserRole = .admin, scan: FolderScanState = .idle) {
            self.route = route
            let app = AppModel(store: nil)
            app.design(role: role)
            app.firstScan.design(state: scan, confirmedEmpty: !scan.busy)
            _app = State(initialValue: app)
        }

        var body: some View {
            Group {
                switch route {
                case .albums: AlbumsLibraryPage()
                case .artists: ArtistsLibraryPage()
                default: HubView(section: .home)
                }
            }
                .environment(\.tabSection, route == nil ? .home : .library)
                .environment(app).environment(player).environment(accent)
                .background(Theme.ground)
        }
    }
}

#Preview("Empty Home, admin") { EmptyLibraryDesign.Board() }
#Preview("Empty Home, user") { EmptyLibraryDesign.Board(role: .user) }
#Preview("Empty Home, scan") { EmptyLibraryDesign.Board(scan: .reading(done: 3_240, total: 8_300)) }
#Preview("Empty Albums") { EmptyLibraryDesign.Board(.albums) }
#Preview("Empty Artists, light") { EmptyLibraryDesign.Board(.artists).preferredColorScheme(.light) }
#endif
