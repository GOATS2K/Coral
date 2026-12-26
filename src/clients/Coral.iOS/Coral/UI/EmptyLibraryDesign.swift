import SwiftUI

#if DEBUG

/// The library tabs of a server with no music, on fake data: for admins, for other users, and during the first scan.
enum EmptyLibraryDesign {
    struct Board: View {
        let section: Section
        @State private var app: AppModel
        @State private var player = Player()
        @State private var accent = Accent()

        /// With a `scan` the tab shows its line, else the empty page.
        init(_ section: Section, role: Components.Schemas.UserRole = .admin, scan: FolderScanState = .idle) {
            self.section = section
            let app = AppModel(store: nil)
            app.design(role: role)
            app.firstScan.design(state: scan, confirmedEmpty: !scan.busy)
            _app = State(initialValue: app)
        }

        var body: some View {
            HubView(section: section).environment(\.tabSection, section)
                .environment(app).environment(player).environment(accent)
                .background(Theme.ground)
        }
    }
}

#Preview("Empty Home, admin") { EmptyLibraryDesign.Board(.home) }
#Preview("Empty Home, user") { EmptyLibraryDesign.Board(.home, role: .user) }
#Preview("Empty Home, scan") { EmptyLibraryDesign.Board(.home, scan: .reading(done: 3_240, total: 8_300)) }
#Preview("Empty Albums") { EmptyLibraryDesign.Board(.albums) }
#Preview("Empty Artists, light") { EmptyLibraryDesign.Board(.artists).preferredColorScheme(.light) }
#endif
