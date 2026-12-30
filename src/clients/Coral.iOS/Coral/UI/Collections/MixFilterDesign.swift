#if DEBUG
import SwiftUI

/// Task 577's states of the Tracks page with fake data (names, keys and BPM from the coral service's test library): the
/// filter chips, a track to start from, and their sheets.
enum MixFilterDesign {
    enum Case { case chips, keyChosen, seed, seedNoKey, none, choices, key, bpm, start, startFound, startNone }

    /// Title, artist, Camelot key, BPM, whether Coral estimated them.
    private static let matches: [(String, String, String, Double, Bool)] = [
        ("Fear Bites VIP (feat. Dynamite MC)", "Riya, Villem, McLeod", "4A", 174, true), ("Things a Re-Arranging", "Calibre", "7A", 174, true),
        ("Deep Everytime", "Calibre", "4A", 175.3, true), ("Refusal (feat. Steo) (Calibre Remix)", "Zero T", "5A", 175, false),
        ("Future Life", "Calibre", "4A", 173, true), ("Right Stuff", "Calibre", "5A", 175.2, true), ("Fairy Tale", "Milkyway", "6A", 174, false),
        ("As Soon As (Nymfo Remix)", "Riya, LSB", "5B", 174, true), ("Dangerous Liaison", "Alix Perez, Zero Tolerance", "7A", 174, true),
    ]

    static let tracks = matches.map { track($0.0, $0.1, $0.2, $0.3, estimated: $0.4) }
    static let seed = track("Light Years", "Calibre", "5A", 174)
    static let noKey = track("Drum & Bass Arena 2019", "Various Artists", nil, 174)

    static func track(_ title: String, _ artist: String, _ key: String?, _ bpm: Double?, estimated: Bool = false) -> Track {
        Track(id: "design-mix-\(title)", title: title, durationInSeconds: 300, trackNumber: 1, discNumber: 1, sortIndex: 0,
              album: .init(id: "design-album", name: "Musique Concrete"),
              artists: [.init(id: artist, name: artist, favorited: false, role: .main)], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000),
              key: key.flatMap(MusicalKey.init).map { .init(camelot: $0.camelot, name: $0.traditional, source: estimated ? .estimated : .tag) },
              bpm: bpm, bpmSource: estimated ? .estimated : .tag)
    }

    static func filter(_ c: Case) -> MixFilter {
        var f = MixFilter()
        switch c {
        case .chips, .start, .startFound, .startNone: break
        case .keyChosen, .key: f.keys = MusicalKey(5, .minor).mixing
        case .bpm: (f.from, f.to) = (172, 176)
        case .seed, .choices: f = MixFilter(from: seed)
        case .seedNoKey: f = MixFilter(from: noKey)
        case .none:
            f = MixFilter(from: seed)
            f.keys = [MusicalKey(5, .major)]
            f.reach(2)
        }
        return f
    }

    @MainActor static func app(_ c: Case, _ notation: KeyNotation) -> AppModel {
        let app = AppModel()
        app.settings.keyNotation = notation
        app.catalog.design(albums: LibraryListsDesign.albums)
        let f = filter(c)
        let shown = c == .none ? [] : f.seed == nil ? tracks.sorted { $0.title < $1.title } : tracks
        app.library.design(tracks: shown, total: c == .none ? 0 : f.isOn ? 123 : 596, filter: f)
        return app
    }

    struct Board: View {
        let c: Case
        @State private var app: AppModel
        @State private var player = Player()
        @State private var accent = Accent()

        init(c: Case, notation: KeyNotation = .camelot) {
            self.c = c
            _app = State(initialValue: MixFilterDesign.app(c, notation))
        }

        var body: some View {
            NavigationStack { TracksView(sheet: sheet) }
                .sheet(isPresented: .constant([.start, .startFound, .startNone].contains(c))) {
                    switch c {
                    case .startFound: StartFromSheet(playing: nil, query: "calibre", found: MixFilterDesign.tracks.filter { $0.title.contains("Calibre") || $0.artistLine == "Calibre" }) { _ in }.environment(app)
                    case .startNone: StartFromSheet(playing: nil, query: "zzqx", found: []) { _ in }.environment(app)
                    default: StartFromSheet(playing: MixFilterDesign.seed) { _ in }.environment(app)
                    }
                }
                .environment(app)
                .environment(player)
                .environment(accent)
                .defaultAppStorage(LibraryListsDesign.store(.tracksTitle))
                .background(Theme.ground)
        }

        private var sheet: MixSheet? {
            switch c {
            case .choices: .choices
            case .key: .key
            case .bpm: .bpm
            default: nil
            }
        }
    }
}

#Preview("Filters") { MixFilterDesign.Board(c: .chips) }
#Preview("Key chosen") { MixFilterDesign.Board(c: .keyChosen) }
#Preview("From a track") { MixFilterDesign.Board(c: .seed) }
#Preview("From a track, traditional, light") { MixFilterDesign.Board(c: .seed, notation: .traditional).preferredColorScheme(.light) }
#Preview("From a track without a key") { MixFilterDesign.Board(c: .seedNoKey) }
#Preview("No match") { MixFilterDesign.Board(c: .none) }
#Preview("Key and BPM") { MixFilterDesign.Board(c: .choices) }
#Preview("Key") { MixFilterDesign.Board(c: .key) }
#Preview("BPM") { MixFilterDesign.Board(c: .bpm) }
#Preview("Start from a track") { MixFilterDesign.Board(c: .startFound) }
#endif
