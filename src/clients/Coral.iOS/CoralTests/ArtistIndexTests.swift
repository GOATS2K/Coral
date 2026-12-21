import XCTest
@testable import Coral

/// Task 381: the Artists tab's letters and groups are built once per change to the artist list, and give what the
/// old per-redraw code gave.
@MainActor
final class ArtistIndexTests: XCTestCase {
    private func artists(_ names: [String]) -> [LibraryArtist] {
        names.enumerated().map { LibraryArtist(id: "a\($0)", name: $1, albums: []) }
            .sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    // The code ArtistsPage.body ran on every redraw before task 381.
    private func oldLetter(_ name: String) -> String {
        let first = name.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: nil).first.map { String($0).uppercased() } ?? "#"
        return ("A"..."Z").contains(first) && first.count == 1 ? first : "#"
    }

    private func oldLetters(_ artists: [LibraryArtist]) -> [String] {
        let present = Set(artists.map { oldLetter($0.name) })
        return (Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ").map(String.init) + ["#"]).filter(present.contains)
    }

    /// The old page's letters and rows in order, for one sort and filter.
    private func oldPage(_ list: [LibraryArtist], zToA: Bool, kept: Set<String>?) -> [[String]] {
        let all = kept.map { k in list.filter { k.contains($0.id) } } ?? list
        let shown = zToA ? Array(all.reversed()) : all
        let groups = Dictionary(grouping: shown) { oldLetter($0.name) }
        let letters = zToA ? Array(oldLetters(all).reversed()) : oldLetters(all)
        return letters.map { [$0] + (groups[$0] ?? []).map(\.id) }
    }

    /// The new page's letters and rows in order, as ArtistsPage.body reads them.
    private func newPage(_ index: ArtistIndex, zToA: Bool, kept: Set<String>?) -> [[String]] {
        let shown = kept.map(index.downloaded) ?? index.all
        let letters = zToA ? Array(shown.letters.reversed()) : shown.letters
        return letters.map { l in
            let g = shown.groups[l] ?? []
            return [l] + (zToA ? g.reversed().map(\.id) : g.map(\.id))
        }
    }

    func testLetters() {
        XCTAssertEqual(ArtistGroups.letter("Émilie"), "E")
        XCTAssertEqual(ArtistGroups.letter("ölaf"), "O")
        XCTAssertEqual(ArtistGroups.letter("2Pac"), "#")
        XCTAssertEqual(ArtistGroups.letter("!!!"), "#")
        XCTAssertEqual(ArtistGroups.letter("山下達郎"), "#")
        XCTAssertEqual(ArtistGroups.letter(""), "#")

        let g = ArtistGroups.build(artists(["Calibre", "2Pac", "Émilie", "alix perez", "Burial", "Break"]))
        XCTAssertEqual(g.letters, ["A", "B", "C", "E", "#"])
        XCTAssertEqual(g.groups["B"]?.map(\.name), ["Break", "Burial"])
        XCTAssertEqual(g.groups["#"]?.map(\.name), ["2Pac"])
    }

    func testDownloadedKeepsOnlyThoseAndDropsEmptyLetters() {
        let list = artists(["Calibre", "Camo", "Burial", "Lenzman"])
        let index = ArtistIndex()
        index.update(artists: list)
        let ids = Set(list.filter { ["Camo", "Lenzman"].contains($0.name) }.map(\.id))
        let d = index.downloaded(ids)
        XCTAssertEqual(d.letters, ["C", "L"])
        XCTAssertEqual(d.groups["C"]?.map(\.name), ["Camo"])
        XCTAssertNil(d.groups["B"])
        XCTAssertTrue(index.downloaded([]).isEmpty)
        XCTAssertFalse(index.all.isEmpty)
    }

    func testMatchesTheOldCode() {
        let list = artists(["Calibre", "camo", "Burial", "Break", "Badbadnotgood", "112", "2Pac", "Émilie", "Ölaf",
                            "A Tribe Called Quest", "Alix Perez", "山下達郎", "[ K S R ]", "Zed Bias", "zero 7"])
        let index = ArtistIndex()
        index.update(artists: list)
        let kept = Set(list.enumerated().filter { $0.offset % 3 == 0 }.map(\.element.id))
        for zToA in [false, true] {
            for k in [nil, kept, Set<String>()] {
                XCTAssertEqual(newPage(index, zToA: zToA, kept: k), oldPage(list, zToA: zToA, kept: k), "zToA \(zToA), kept \(String(describing: k))")
            }
        }
    }

    func testBuildsOncePerChange() {
        let index = ArtistIndex()
        let list = artists(["Calibre", "Camo", "Burial"])
        index.update(artists: list)
        XCTAssertEqual(index.builds, 1)
        _ = index.all; _ = index.all
        let ids: Set = [list[0].id]
        _ = index.downloaded(ids); _ = index.downloaded(ids)
        XCTAssertEqual(index.builds, 2, "a second ask with the same set is a lookup")
        _ = index.downloaded([list[1].id])
        XCTAssertEqual(index.builds, 3, "a new set builds again")
        index.update(artists: list + artists(["Lenzman"]))
        _ = index.downloaded([list[1].id])
        XCTAssertEqual(index.builds, 5, "new artists build again, and so does the downloaded set")
    }

    func testAppModelBuildsWhenArtistsChange() {
        let app = AppModel(store: nil)
        let before = app.artistIndex.builds
        app.design(artists: artists(["Calibre", "Burial"]))
        XCTAssertEqual(app.artistIndex.builds, before + 1)
        XCTAssertEqual(app.artistIndex.all.letters, ["B", "C"])
    }

    /// The cost that left each redraw: building over a library-size list, against what body does now.
    func testBuildCost() {
        let list = artists((0..<5_000).map { "\(String(UnicodeScalar(65 + $0 % 26)!))ärtist \($0)" })
        measure { _ = ArtistGroups.build(list) }
    }

    func testReadCost() {
        let list = artists((0..<5_000).map { "\(String(UnicodeScalar(65 + $0 % 26)!))ärtist \($0)" })
        let index = ArtistIndex()
        index.update(artists: list)
        let ids = Set(list.prefix(500).map(\.id))
        _ = index.downloaded(ids)
        measure {
            for _ in 0..<100 {
                _ = index.all.letters
                _ = index.downloaded(ids).letters
            }
        }
    }

    /// Task 385: an artist's picture and releases are a lookup by id, with the old search's answer (the first match).
    func testArtistCoverIsALookup() {
        let art = Artwork(small: "s", medium: "m", original: "o", colors: [])
        let app = AppModel(store: nil)
        app.design(artists: [LibraryArtist(id: "a1", name: "Burial", albums: [], artwork: art),
                             LibraryArtist(id: "a2", name: "Calibre", albums: []),
                             LibraryArtist(id: "a1", name: "Burial again", albums: [])])
        XCTAssertEqual(app.artistCover("a1")?.small, "s")
        XCTAssertNil(app.artistCover("a2"))
        XCTAssertNil(app.artistCover("missing"))
        XCTAssertEqual(app.artistIndex.byId["a1"]?.name, "Burial")
    }
}
