#if DEBUG
import SwiftUI

/// The Library tab with fake data (names from the coral service's test library).
enum LibraryDesign {
    static let label = Route.group(.label("Hyperdub"), "Hyperdub")

    /// Name, artist, date, label, number, genre. Newest added first.
    private static let rows: [(String, String, String, String?, String?, String)] = [
        ("Untrue", "Burial", "2007-11-05", "Hyperdub", "HDBCD002", "Dubstep"),
        ("Double Cup", "DJ Rashad", "2013-10-21", "Hyperdub", "HDBCD020", "Footwork"),
        ("Rival Dealer", "Burial", "2013-12", "Hyperdub", nil, "Dubstep"),
        ("Black Secret Technology", "A Guy Called Gerald", "2935", "Hyperdub", nil, "Drum & Bass"),
        ("A Little While Longer", "Lenzman", "2021-05-14", "The North Quarter", "NQ030", "Drum & Bass"),
        ("NQ State of Mind, Vol. 3", variousArtists, "2022", "The North Quarter", nil, "Drum & Bass"),
        ("Pacific", "山下達郎", "1978", nil, nil, "Fusion"),
    ]

    static func albums(olderServer: Bool = false) -> [Album] {
        rows.enumerated().map { i, r in
            var a = Album(id: "design-library-\(i)", name: r.0, artists: [.init(id: r.1, name: r.1, favorited: false)],
                          _type: r.1 == variousArtists ? .compilation : .album, releaseYear: 0, releaseDate: r.2,
                          createdAt: Date(timeIntervalSince1970: 1_797_000_000 - Double(i) * 86_400), favorited: false)
            a.trackCount = 12
            if olderServer { return a }
            a.label = r.3.map { .init(id: $0, name: $0) }
            a.catalogNumber = r.4
            a.genres = [.init(id: r.5, name: r.5)]
            return a
        }
    }

    static let mixes: [Track] = [("Essential Mix", "Burial", 0, 7_140), ("NQ State of Mind, Vol. 3 (Continuous DJ Mix)", variousArtists, 5, 4_517),
                                 ("Live at Plastic People", "DJ Rashad", 1, 3_600), ("Guest mix", "Lenzman", 4, 1_990)].map { title, artist, album, seconds in
        Track(id: title, title: title, durationInSeconds: seconds, trackNumber: 1, discNumber: 1, sortIndex: 0,
              album: .init(id: "design-library-\(album)", name: rows[album].0), artists: [.init(id: artist, name: artist, favorited: false, role: .main)],
              genres: [], favorited: false, format: .init(sampleRate: 44_100, bitrate: 320))
    }

    struct Board: View {
        let route: Route?
        @State private var app: AppModel
        @State private var player = Player()
        @State private var accent = Accent()

        /// Nil: the overview.
        init(_ route: Route? = nil, olderServer: Bool = false, mixes: [Track] = LibraryDesign.mixes) {
            self.route = route
            let app = AppModel(store: nil)
            app.catalog.design(albums: LibraryDesign.albums(olderServer: olderServer))
            if !olderServer { app.mixes.design(mixes) }
            _app = State(initialValue: app)
        }

        var body: some View {
            Group {
                switch route {
                case .labels: LabelsPage()
                case .mixes: MixesPage()
                case .genres: GenresPage()
                case .years: YearsPage()
                case .downloaded: DownloadedPage()
                case .group(let key, let name): if case .label = key { LabelPage(key: key, name: name) } else { AlbumGroupPage(key: key, name: name) }
                default: HubView(section: .library)
                }
            }
            .environment(\.tabSection, .library)
            .environment(app).environment(player).environment(accent)
            .background(Theme.ground)
        }
    }
}

#Preview("Library") { LibraryDesign.Board() }
#Preview("Library, light") { LibraryDesign.Board().preferredColorScheme(.light) }
#Preview("Library, largest text") { LibraryDesign.Board().dynamicTypeSize(.accessibility5) }
#Preview("Mixes") { LibraryDesign.Board(.mixes) }
#Preview("Labels") { LibraryDesign.Board(.labels) }
#Preview("A label") { LibraryDesign.Board(LibraryDesign.label) }
#Preview("Genres") { LibraryDesign.Board(.genres) }
#Preview("Years") { LibraryDesign.Board(.years) }
#endif
