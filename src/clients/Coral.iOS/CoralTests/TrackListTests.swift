import XCTest
@testable import Coral

/// Task 385: the Tracks page's list is sorted and grouped once per sort and track list (off the main thread), the
/// search keeps the order, and both give what the old per-render code gave.
final class TrackListTests: XCTestCase {
    static func track(_ id: String, _ title: String, artists: [String], album: String = "Album") -> Track {
        Track(id: id, title: title, durationInSeconds: 200, trackNumber: 1, discNumber: 1, sortIndex: 0,
              album: .init(id: "al-\(album)", name: album),
              artists: artists.map { .init(id: "ar-\($0)", name: $0, favorited: false, role: .main) }, genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    /// Ties (same title, same artist), names under # ("2Pac", "!!!", "山下達郎", ""), accents and case.
    static let fixture: [Track] = [
        track("1", "Archangel", artists: ["Burial"], album: "Untrue"),
        track("2", "Untrue", artists: ["Burial"], album: "Untrue"),
        track("3", "Near Dark", artists: ["Burial"], album: "Untrue"),
        track("4", "Changes", artists: ["2Pac"]),
        track("5", "California Love", artists: ["2Pac", "Dr. Dre"]),
        track("6", "Sparkle", artists: ["山下達郎"]),
        track("7", "!!!", artists: ["!!!"]),
        track("8", "", artists: ["Nobody"]),
        track("9", "Émilie", artists: ["Calibre"], album: "Musique Concrete"),
        track("10", "emilie", artists: ["calibre"]),
        track("11", "Intro", artists: ["Calibre"]),
        track("12", "Intro", artists: ["Burial"]),
        track("13", "Intro", artists: ["Burial"]),
        track("14", "2 Of Amerikaz Most Wanted", artists: ["2Pac", "Snoop Dogg"]),
        track("15", "aquemini", artists: ["OutKast"], album: "Aquemini"),
        track("16", "Aquemini", artists: ["OutKast"], album: "Aquemini"),
        track("17", "Track 10", artists: ["A"]),
        track("18", "Track 2", artists: ["A"]),
        track("19", "Zebra", artists: ["Émile"]),
        track("20", "Ölaf", artists: ["émile"]),
    ]

    // The code LibraryTracks.loadTracks, TracksView.filtered and TracksView.groups ran before task 385.
    static func oldTitleSort(_ all: [Track]) -> [Track] {
        all.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
    }

    static func oldFiltered(_ all: [Track], sort: String, query: String) -> [Track] {
        let hashLast: (Track) -> Bool = { ArtistGroups.letter(sort == "artist" ? $0.artistLine : $0.title) == "#" }
        let sorted = sort == "artist"
            ? all.sorted { a, b in
                let c = a.artistLine.localizedStandardCompare(b.artistLine)
                return c == .orderedSame ? a.title.localizedStandardCompare(b.title) == .orderedAscending : c == .orderedAscending
            }
            : all
        let ordered = sorted.filter { !hashLast($0) } + sorted.filter(hashLast)
        let q = query.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return ordered }
        return ordered.filter { $0.title.localizedStandardContains(q) || $0.artistLine.localizedStandardContains(q) || $0.album.name.localizedStandardContains(q) }
    }

    static func oldGroups(_ tracks: [Track], by sort: String) -> [(letter: String, offsets: [Int])] {
        var out: [(letter: String, offsets: [Int])] = []
        for (i, t) in tracks.enumerated() {
            let l = ArtistGroups.letter(sort == "artist" ? t.artistLine : t.title)
            if out.last?.letter == l { out[out.count - 1].offsets.append(i) } else { out.append((l, [i])) }
        }
        return out
    }

    private func check(_ all: [Track], sort: String, query: String = "", file: StaticString = #filePath, line: UInt = #line) {
        let base = Self.oldTitleSort(all)
        let old = Self.oldFiltered(base, sort: sort, query: query)
        let list = TrackList.build(TrackList.byTitle(all), sort: sort).filtered(query)
        XCTAssertEqual(list.tracks.map(\.id), old.map(\.id), "order, \(sort) \"\(query)\"", file: file, line: line)
        let oldGroups = Self.oldGroups(old, by: sort)
        XCTAssertEqual(list.groups.map(\.letter), oldGroups.map(\.letter), "letters, \(sort) \"\(query)\"", file: file, line: line)
        XCTAssertEqual(list.groups.map { Array($0.range) }, oldGroups.map(\.offsets), "rows, \(sort) \"\(query)\"", file: file, line: line)
    }

    func testMatchesTheOldCode() {
        for sort in ["title", "artist"] {
            for query in ["", "intro", "  Burial ", "untrue", "émile", "2", "zzqx"] {
                check(Self.fixture, sort: sort, query: query)
                check(Self.fixture.reversed(), sort: sort, query: query)
            }
        }
    }

    func testTiesKeepTheServerOrder() {
        let list = TrackList.build(TrackList.byTitle(Self.fixture), sort: "title")
        // Three "Intro"s: the server's order.
        XCTAssertEqual(list.tracks.filter { $0.title == "Intro" }.map(\.id), ["11", "12", "13"])
        // Artist, then title; same artist and title keeps the title order.
        let byArtist = TrackList.build(TrackList.byTitle(Self.fixture), sort: "artist")
        XCTAssertEqual(byArtist.tracks.filter { $0.title == "Intro" }.map(\.id), ["12", "13", "11"])
    }

    func testNamesUnderHashGoLast() {
        let list = TrackList.build(TrackList.byTitle(Self.fixture), sort: "title")
        XCTAssertEqual(list.groups.last?.letter, "#")
        let hash = list.groups.last!.range.map { list.tracks[$0].title }
        XCTAssertEqual(Set(hash), ["!!!", "", "2 Of Amerikaz Most Wanted"])
        XCTAssertEqual(list.groups.first { $0.letter == "E" }.map { $0.range.map { list.tracks[$0].id } }, ["10", "9"])
        XCTAssertEqual(list.groups.first { $0.letter == "O" }.map { $0.range.map { list.tracks[$0].id } }, ["20"])

        let byArtist = TrackList.build(TrackList.byTitle(Self.fixture), sort: "artist")
        let artistHash = byArtist.groups.last!.range.map { byArtist.tracks[$0].artistLine }
        XCTAssertEqual(Set(artistHash), ["2Pac", "2Pac & Dr. Dre", "2Pac & Snoop Dogg", "山下達郎", "!!!"])
        XCTAssertEqual(byArtist.groups.map(\.letter), ["A", "B", "C", "E", "N", "O", "#"])
    }

    func testGroupsAreRunsWithGlobalIndexes() {
        XCTAssertEqual(TrackList.runs([]), [])
        XCTAssertEqual(TrackList.runs(["A"]), [TrackGroup(letter: "A", range: 0..<1)])
        XCTAssertEqual(TrackList.runs(["A", "A", "B", "#", "#"]),
                       [TrackGroup(letter: "A", range: 0..<2), TrackGroup(letter: "B", range: 2..<3), TrackGroup(letter: "#", range: 3..<5)])
    }

    func testSearchKeepsTheOrderAndRegroups() {
        let list = TrackList.build(TrackList.byTitle(Self.fixture), sort: "title")
        let found = list.filtered("burial")
        XCTAssertEqual(found.tracks.map(\.id), ["1", "12", "13", "3", "2"])
        XCTAssertEqual(found.groups, [TrackGroup(letter: "A", range: 0..<1), TrackGroup(letter: "I", range: 1..<3),
                                      TrackGroup(letter: "N", range: 3..<4), TrackGroup(letter: "U", range: 4..<5)])
        // Rows are keyed by track and keep their place in the list (where playback starts).
        XCTAssertEqual(found.groups.flatMap { found.rows($0).map(\.id) }, ["1", "12", "13", "3", "2"])
        XCTAssertEqual(found.groups.flatMap { found.rows($0).map(\.index) }, [0, 1, 2, 3, 4])
        XCTAssertEqual(list.filtered("   ").id, list.id, "an empty query is the list itself")
        XCTAssertTrue(list.filtered("zzqx").tracks.isEmpty)
        XCTAssertTrue(list.filtered("zzqx").groups.isEmpty)
    }

    /// Saturn's size. The old grouping copied the growing group once per track; this is one pass.
    static func big(_ n: Int = 28_742) -> [Track] {
        let names = fixture
        return (0..<n).map { i in
            let t = names[i % names.count]
            return track("b\(i)", "\(t.title) \(i % 97)", artists: t.artists.map(\.name), album: t.album.name)
        }
    }

    func testBuildAtSaturnSize() {
        let all = TrackList.byTitle(Self.big())
        measure { _ = TrackList.build(all, sort: "artist") }
    }

    func testSearchAtSaturnSize() {
        let list = TrackList.build(TrackList.byTitle(Self.big()), sort: "title")
        measure { _ = list.filtered("intro") }
    }

    func testGroupingIsLinear() {
        // 50,000 letters in runs: one pass, well under the old copy-per-track time (which took seconds).
        let letters = (0..<50_000).map { ["A", "B", "C"][($0 / 1000) % 3] }
        let start = Date()
        let groups = TrackList.runs(letters)
        XCTAssertEqual(groups.count, 50)
        XCTAssertEqual(groups.map(\.range.count).reduce(0, +), 50_000)
        XCTAssertLessThan(Date().timeIntervalSince(start), 0.5)
    }
}

/// LibraryTracks builds each list once per sort and track list.
@MainActor
final class LibraryTracksTests: XCTestCase {
    func testBuildsOncePerSortAndTrackList() async {
        let app = AppModel(store: nil)
        let library = app.library
        library.design(tracks: TrackListTests.fixture)
        await library.prepare(sort: "title")
        await library.prepare(sort: "title")
        XCTAssertEqual(library.builds, 1)
        XCTAssertEqual(library.lists["title"]?.tracks.map(\.id),
                       TrackListTests.oldFiltered(TrackListTests.oldTitleSort(TrackListTests.fixture), sort: "title", query: "").map(\.id))
        await library.prepare(sort: "artist")
        await library.prepare(sort: "title")
        XCTAssertEqual(library.builds, 2, "each sort once")
        // New tracks: the old lists stay on screen until the new one is built, then the old ones go.
        library.design(tracks: Array(TrackListTests.fixture.prefix(5)))
        XCTAssertEqual(library.lists["title"]?.tracks.count, TrackListTests.fixture.count)
        XCTAssertNotNil(library.lists["artist"])
        await library.prepare(sort: "title")
        XCTAssertEqual(library.builds, 3)
        XCTAssertNil(library.lists["artist"])
        XCTAssertEqual(library.lists["title"]?.tracks.count, 5)
    }

    nonisolated private static func dto(_ id: String, _ title: String) -> Components.Schemas.TrackDto {
        .init(id: id, title: title, durationInSeconds: 200, trackNumber: 1, discNumber: 1, sortIndex: 0, artists: [],
              album: .init(id: "al", name: "Album", artists: [], releaseYear: 2020, createdAt: Date(timeIntervalSince1970: 0), favorited: false),
              genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000))
    }

    /// A forced reload wins over an older load that finishes later: the older one writes nothing.
    func testAnOlderLoadNeverOverwritesANewerOne() async {
        let library = AppModel(store: nil).library
        let older = Task {
            await library.load(force: true) {
                // Slow, and deaf to cancellation: it answers after the newer load is done.
                await withCheckedContinuation { c in DispatchQueue.global().asyncAfter(deadline: .now() + 0.3) { c.resume() } }
                return [Self.dto("old", "Old")]
            }
        }
        try? await Task.sleep(for: .milliseconds(50))
        await library.load(force: true) { [Self.dto("new", "New")] }
        XCTAssertEqual(library.tracks?.map(\.id), ["new"])
        await older.value
        XCTAssertEqual(library.tracks?.map(\.id), ["new"], "the older load wrote over the newer one")
        XCTAssertNil(library.tracksError)
        // Nothing is left loading: a load that isn't forced has nothing to do.
        await library.load(force: false) { XCTFail("loaded again"); return [] }
    }

    /// A failed older load doesn't show its error over a newer load's tracks.
    func testAnOlderFailureIsDropped() async {
        let library = AppModel(store: nil).library
        let older = Task {
            await library.load(force: true) {
                await withCheckedContinuation { c in DispatchQueue.global().asyncAfter(deadline: .now() + 0.3) { c.resume() } }
                throw URLError(.timedOut)
            }
        }
        try? await Task.sleep(for: .milliseconds(50))
        await library.load(force: true) { [Self.dto("new", "New")] }
        await older.value
        XCTAssertEqual(library.tracks?.map(\.id), ["new"])
        XCTAssertNil(library.tracksError)
    }
}
