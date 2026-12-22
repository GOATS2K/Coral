#if DEBUG
import SwiftUI

/// Task 381's states of the Artists tab with fake artists (names from the coral service's test library): A to Z,
/// Z to A, Downloaded only, and Downloaded only with nothing on the phone. The real hub, with its own settings store,
/// so a preview or shot leaves the app's settings alone.
enum ArtistsDesign {
    enum Case: String, CaseIterable {
        case aToZ = "artists-a-z", zToA = "artists-z-a", downloaded = "artists-downloaded",
             nothingDownloaded = "artists-nothing-downloaded"
    }

    static let names: [(String, Int)] = [
        ("112", 1), ("2Pac", 1), ("A Tribe Called Quest", 1), ("Alix Perez", 3), ("Anile", 2), ("Artificial Intelligence", 3),
        ("Badbadnotgood", 1), ("Blu Mar Ten", 1), ("Break", 3), ("Burial", 1), ("Calibre", 3), ("Camo", 2),
        ("Children of Zeus", 1), ("Craig David", 1), ("Lenzman", 4), ("Metrik", 1), ("山下達郎", 1),
    ]

    static var artists: [LibraryArtist] {
        names.enumerated().map { i, n in LibraryArtist(id: "design-artist-\(i)", name: n.0, albums: [], releaseCount: n.1) }
            .sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    /// The artists with a download in the Downloaded only case.
    static let downloaded = ["Alix Perez", "Calibre", "Lenzman", "2Pac"]

    @MainActor static func app(_ c: Case) -> AppModel {
        let app = AppModel()
        let all = artists
        app.catalog.design(artists: all)
        let kept = c == .downloaded ? all.filter { downloaded.contains($0.name) } : []
        let entries = kept.enumerated().map { n, a in
            var t = DownloadProgressDesign.track(n + 1)
            t.artists = [.init(id: a.id, name: a.name, favorited: false, role: .main)]
            return Downloads.Entry(track: t, container: "flac", size: 30_000_000, status: "Ready")
        }
        if !entries.isEmpty {
            var i = DownloadProgressDesign.item(DownloadProgressDesign.cases[0])
            i.entries = entries
            app.downloads.design(items: [i], onDisk: Set(entries.map(\.track.id)), downloading: nil, transfer: nil)
        }
        return app
    }

    /// The settings the case's hub reads, in a store of its own.
    static func store(_ c: Case) -> UserDefaults {
        let s = UserDefaults(suiteName: "app.coral.ios.design.\(c.rawValue)")!
        s.set(c == .zToA, forKey: "artistsZToA")
        s.set(c == .downloaded || c == .nothingDownloaded, forKey: "artistsDownloadedOnly")
        return s
    }

    struct Board: View {
        let c: Case
        @State private var app: AppModel
        @State private var accent = Accent()

        init(c: Case) {
            self.c = c
            _app = State(initialValue: ArtistsDesign.app(c))
        }

        var body: some View {
            HubView(section: .artists)
                .environment(app)
                .environment(accent)
                .environment(\.tabSection, .artists)
                .defaultAppStorage(ArtistsDesign.store(c))
                .background(Theme.ground)
        }
    }
}

#Preview("Artists A to Z") { ArtistsDesign.Board(c: .aToZ) }
#Preview("Artists Z to A") { ArtistsDesign.Board(c: .zToA) }
#Preview("Artists, downloaded only") { ArtistsDesign.Board(c: .downloaded) }
#Preview("Artists, nothing downloaded") { ArtistsDesign.Board(c: .nothingDownloaded) }
#Preview("Artists A to Z, light") { ArtistsDesign.Board(c: .aToZ).preferredColorScheme(.light) }
#endif
