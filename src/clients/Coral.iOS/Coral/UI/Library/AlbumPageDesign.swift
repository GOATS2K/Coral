#if DEBUG
import SwiftUI

/// The album page with fake data (names from the test library), for its details line: full, month and year dates, on a
/// small phone (375pt wide) and with large text. A Portuguese date is one of the longest.
enum AlbumPageDesign {
    enum Case: String, CaseIterable {
        case day = "album-day", month = "album-month", year = "album-year", longGenre = "album-long-genre",
             large = "album-large", largest = "album-largest"

        var releaseDate: String {
            switch self {
            case .month: "1998-09"
            case .year: "1998"
            default: "1998-09-29"
            }
        }
        var genre: String { self == .longGenre ? "Southern Hip-Hop and Rap" : "Hip-Hop" }
        var size: DynamicTypeSize {
            switch self {
            case .large: .xxxLarge
            case .largest: .accessibility5
            default: .large
            }
        }
    }

    static func detail(_ c: Case) -> AlbumDetail {
        let artist = ArtistRef(id: "design-artist-OutKast", name: "OutKast", favorited: false)
        let titles = ["Hold On, Be Strong", "Return Of The 'G'", "Rosa Parks", "Skew It On The Bar-B", "Aquemini", "Synthesizer"]
        let tracks = titles.enumerated().map { i, title in
            Track(id: "design-track-\(i)", title: title, durationInSeconds: 740, trackNumber: Int32(i + 1), discNumber: 1, sortIndex: Int32(i),
                  album: .init(id: "design-album", name: "Aquemini"),
                  artists: [.init(id: artist.id, name: artist.name, favorited: false, role: .main)],
                  genre: .init(id: "design-genre", name: c.genre), genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000))
        }
        return AlbumDetail(id: "design-album", name: "Aquemini", artists: [artist], releaseYear: 1998, releaseDate: c.releaseDate,
                           createdAt: Date(timeIntervalSince1970: 0), favorited: false, tracks: tracks, genres: [])
    }

    struct Board: View {
        let c: Case
        /// A small phone's width.
        var width: CGFloat? = 375
        @State private var player = Player()

        var body: some View {
            NavigationStack { AlbumView(design: AlbumPageDesign.detail(c)) }
                .environment(player)
                .dynamicTypeSize(c.size)
                .frame(width: width)
                .frame(maxWidth: .infinity)
                .background(Theme.ground)
        }
    }
}

#Preview("Album, day") { AlbumPageDesign.Board(c: .day).environment(AppModel()).environment(Accent()) }
#Preview("Album, largest text") { AlbumPageDesign.Board(c: .largest).environment(AppModel()).environment(Accent()) }
#endif
