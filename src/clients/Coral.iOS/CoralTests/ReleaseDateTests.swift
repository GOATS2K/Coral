import XCTest
@testable import Coral

/// The album page's release date: only the parts the file has, in the phone's language, never moved by a time zone.
final class ReleaseDateTests: XCTestCase {
    private func text(_ date: String, _ locale: String, spoken: Bool = false) -> String? {
        ReleaseDate(date)?.text(locale: Locale(identifier: locale), spoken: spoken)
    }

    private func album(_ date: String?, year: Int32) -> Album {
        Album(id: "a", name: "a", artists: [], releaseYear: year, releaseDate: date, createdAt: Date(timeIntervalSince1970: 0), favorited: false)
    }

    func testOnlyTheKnownPartsAreShown() {
        XCTAssertEqual(text("2021-05-14", "en_GB"), "14 May 2021")
        XCTAssertEqual(text("2021-05", "en_GB"), "May 2021")
        XCTAssertEqual(text("2021", "en_GB"), "2021")
    }

    func testTheLanguageAndOrderOfThePhone() {
        XCTAssertEqual(text("2021-09-14", "en_GB"), "14 Sep 2021")
        XCTAssertEqual(text("2021-09-14", "en_US"), "Sep 14, 2021")
        XCTAssertEqual(text("2021-09-14", "de_DE"), "14. Sept. 2021")
        XCTAssertEqual(text("2021-09-14", "ja_JP"), "2021年9月14日")
        XCTAssertEqual(text("2021-09", "ja_JP"), "2021年9月")
        XCTAssertEqual(text("2021", "ja_JP"), "2021", "a year alone stays as it was")
    }

    func testVoiceOverReadsTheFullMonth() {
        XCTAssertEqual(text("2021-09-14", "en_GB", spoken: true), "14 September 2021")
        XCTAssertEqual(text("2021-09", "en_GB", spoken: true), "September 2021")
    }

    func testAWrappedDetailsLineKeepsShortPartsWhole() {
        XCTAssertEqual(AlbumDetailsLine.wrapping("Hip-Hop · 29 Sep 1998 · 1 h 14 min"), "Hip-Hop\u{A0}· 29\u{A0}Sep\u{A0}1998\u{A0}· 1\u{A0}h\u{A0}14\u{A0}min")
        XCTAssertEqual(AlbumDetailsLine.wrapping("29 de set. de 1998 · 6 tracks"), "29 de set. de 1998\u{A0}· 6\u{A0}tracks")
    }

    func testARightToLeftDateIsIsolated() throws {
        let t = try XCTUnwrap(text("2021-09-14", "ar_SA"))
        XCTAssertTrue(t.hasPrefix("\u{2068}") && t.hasSuffix("\u{2069}"), t)
        XCTAssertTrue(t.contains("٢٠٢١"), "not the Gregorian year: \(t)")
    }

    func testAPhoneWithAnotherCalendarShowsTheFilesYear() {
        XCTAssertEqual(text("2021-05-14", "en_GB@calendar=buddhist"), "14 May 2021")
        XCTAssertEqual(text("2021-05-14", "en_GB@calendar=japanese"), "14 May 2021")
    }

    func testNoTimeZoneMovesTheDay() {
        let before = NSTimeZone.default
        defer { NSTimeZone.default = before }
        for zone in ["Pacific/Pago_Pago", "Pacific/Kiritimati", "Europe/London"] {
            NSTimeZone.default = TimeZone(identifier: zone)!
            XCTAssertEqual(text("2021-01-01", "en_GB"), "1 Jan 2021", zone)
            XCTAssertEqual(text("2020-12-31", "en_GB"), "31 Dec 2020", zone)
            XCTAssertEqual(text("2021-01", "en_GB"), "Jan 2021", zone)
        }
    }

    func testBrokenDatesAreNotRead() {
        for bad in ["", "21", "2021-", "2021-5", "2021-13", "2021-00", "2021-02-30", "2021-05-00", "2021-05-14T10:00:00", "2021/05/14", "20210514",
                    "-2021", "0000", "abcd", "٢٠٢١"] {
            XCTAssertNil(ReleaseDate(bad), bad)
        }
        XCTAssertNotNil(ReleaseDate("2020-02-29"))
    }

    func testAnAlbumFallsBackToItsYear() {
        let gb = Locale(identifier: "en_GB")
        XCTAssertEqual(ReleaseDate(album("2021-02-30", year: 2021))?.text(locale: gb), "2021")
        XCTAssertEqual(ReleaseDate(album(nil, year: 2021))?.text(locale: gb), "2021", "an older server")
        XCTAssertEqual(ReleaseDate(album("2021", year: 0))?.text(locale: gb), "2021", "a date that can't exist leaves releaseYear 0")
        XCTAssertNil(ReleaseDate(album(nil, year: 0)))
    }

    /// The app has only English text, so `Locale.current` is en_JP on a Japanese phone.
    func testThePhonesLanguageWithItsRegion() {
        let date = ReleaseDate("2021-09-14")
        XCTAssertEqual(date?.text(locale: .phone(languages: ["ja"], region: .japan)), "2021年9月14日")
        XCTAssertEqual(date?.text(locale: .phone(languages: ["en-US", "ja"], region: .unitedKingdom)), "14 Sep 2021")
        XCTAssertEqual(date?.text(locale: .phone(languages: ["zh-Hans-CN"], region: nil)), "2021年9月14日")
        XCTAssertEqual(Locale.phone(languages: [], region: nil), .current)
    }

    // MARK: Order

    /// 2008 with a date that can't exist, then 2007 by day, month and year, then the end of 2006.
    private let releases: [(String, Int32, String?)] = [
        ("year", 2007, "2007"), ("november", 2007, "2007-11-05"), ("impossible", 0, "2008"), ("month", 2007, "2007-05"),
        ("february", 2007, "2007-02-10"), ("2006", 2006, "2006-12-31"), ("none", 0, nil),
    ]

    private var albums: [Album] {
        releases.map { Album(id: $0.0, name: $0.0, artists: [], releaseYear: $0.1, releaseDate: $0.2, createdAt: Date(timeIntervalSince1970: 0), favorited: false) }
    }

    func testNewestFirst() {
        XCTAssertEqual(ReleaseOrder.sort(albums).map(\.id), ["impossible", "november", "february", "month", "year", "2006", "none"])
    }

    func testOldestFirstKeepsFullDatesFirstInAYear() {
        XCTAssertEqual(ReleaseOrder.sort(albums, newest: false).map(\.id), ["none", "2006", "february", "november", "month", "year", "impossible"])
    }

    func testTheSameDateFallsToTheNextRule() {
        func album(_ id: String, _ type: AlbumType) -> Album {
            Album(id: id, name: id, artists: [], _type: type, releaseYear: 2021, releaseDate: "2021-05-14", createdAt: Date(timeIntervalSince1970: 0), favorited: false)
        }
        let same = [album("b", .album), album("s", .single), album("a", .album), album("e", .ep)]
        XCTAssertEqual(ReleaseOrder.sort(same).map(\.id), ["b", "s", "a", "e"], "as they were")
        for newest in [true, false] {
            XCTAssertEqual(ReleaseGroup.sorted(same, newest: newest).map(\.id), ["a", "b", "e", "s"], "type, then name")
        }
    }

    func testTheAlbumsTabSortsByTheFullDate() {
        XCTAssertEqual(AlbumOrder.sort(albums, by: .year, played: [:]).map(\.id), ReleaseOrder.sort(albums).map(\.id))
        XCTAssertEqual(AlbumOrder.sort(albums, by: .artist, played: [:]).map(\.id), ReleaseOrder.sort(albums).map(\.id), "one artist's albums")
    }
}
