import UIKit
import XCTest
@testable import Coral

/// Task 386: the decoded cover cache stays under its byte limit, so memory stops growing with the covers seen.
final class ImageStoreTests: XCTestCase {
    private func image(side: Int, scale: CGFloat = 1) -> UIImage {
        let format = UIGraphicsImageRendererFormat()
        format.scale = scale
        return UIGraphicsImageRenderer(size: CGSize(width: side, height: side), format: format).image { ctx in
            UIColor.red.setFill()
            ctx.fill(CGRect(x: 0, y: 0, width: side, height: side))
        }
    }

    private func url(_ i: Int) -> URL { URL(string: "https://coral.test/art/\(i).jpg")! }

    func testCostIsDecodedBytes() {
        XCTAssertEqual(ImageStore.cost(image(side: 100)), 100 * 100 * 4)
        XCTAssertEqual(ImageStore.cost(image(side: 100, scale: 3)), 300 * 300 * 4)
    }

    func testTheCacheStaysUnderItsByteLimit() {
        let one = image(side: 512)   // 1 MB decoded. Each cover is its own image, as in the app.
        let limit = 8 << 20
        let store = ImageStore(countLimit: 400, costLimit: limit)
        for i in 0..<40 { store.remember(image(side: 512), for: url(i)) }
        let held = (0..<40).filter { store.cached(url($0)) != nil }
        XCTAssertFalse(held.isEmpty)
        XCTAssertLessThanOrEqual(held.count * ImageStore.cost(one), limit)
        XCTAssertNotNil(store.cached(url(39)), "the newest cover is kept")
    }

    func testTheAppLimits() {
        XCTAssertEqual(ImageStore.costLimit, 64 << 20)
        XCTAssertEqual(ImageStore.countLimit, 400)
    }
}
