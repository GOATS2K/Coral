import XCTest
@testable import Coral

/// Task 386: the cover colour cache keeps the covers used last, up to its limit.
final class CoverColorCacheTests: XCTestCase {
    private func url(_ i: Int) -> URL { URL(string: "https://coral.test/art/\(i).jpg")! }
    private func colors(_ i: Int) -> CoverColors { CoverColors(hue: Double(i), saturation: 0.5, meanLuminance: 0.5) }

    func testStopsAtItsLimit() {
        var cache = CoverColorCache(limit: 3)
        for i in 0..<10 { cache.set(colors(i), for: url(i)) }
        XCTAssertEqual(cache.count, 3)
        XCTAssertNil(cache.colors(for: url(6)))
        XCTAssertEqual(cache.colors(for: url(9)), colors(9))
    }

    func testDropsTheCoverUsedLongestAgo() {
        var cache = CoverColorCache(limit: 2)
        cache.set(colors(1), for: url(1))
        cache.set(colors(2), for: url(2))
        XCTAssertEqual(cache.colors(for: url(1)), colors(1))   // 1 is now the newest
        cache.set(colors(3), for: url(3))
        XCTAssertNil(cache.colors(for: url(2)))
        XCTAssertEqual(cache.colors(for: url(1)), colors(1))
        XCTAssertEqual(cache.colors(for: url(3)), colors(3))
    }

    func testSettingAgainReplacesAndKeeps() {
        var cache = CoverColorCache(limit: 2)
        cache.set(colors(1), for: url(1))
        cache.set(colors(2), for: url(2))
        cache.set(colors(5), for: url(1))
        cache.set(colors(3), for: url(3))
        XCTAssertEqual(cache.count, 2)
        XCTAssertEqual(cache.colors(for: url(1)), colors(5))
        XCTAssertNil(cache.colors(for: url(2)))
    }

    func testTheAppLimit() {
        XCTAssertEqual(CoverColorCache().limit, 256)
    }
}
