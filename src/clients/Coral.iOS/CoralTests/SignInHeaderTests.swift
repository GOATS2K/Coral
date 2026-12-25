import SwiftUI
import UIKit
import XCTest
@testable import Coral

/// Task 504: with Reduce Motion the sign-in form takes its new place at once when the cursor goes into a field, so the
/// large logo must be gone from it at once too.
@MainActor
final class SignInHeaderTests: XCTestCase {
    func testTheLargeLogoNeverCoversTheFormWithReduceMotion() async throws {
        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let window = UIWindow(windowScene: scene)
        window.windowLevel = .alert + 1
        window.rootViewController = UIHostingController(rootView: SignInView(server: "http://192.168.1.20:5031", local: true, withPassword: true)
            .environment(AppModel(store: nil)).environment(\._accessibilityReduceMotion, true))
        window.makeKeyAndVisible()
        defer {
            window.endEditing(true)
            window.isHidden = true
            window.rootViewController = nil
        }
        try await Task.sleep(for: .seconds(1))
        let field = try XCTUnwrap(Self.fields(window).first, "no server field")
        func top() -> CGFloat { field.convert(field.bounds, to: window).minY }
        let before = top()
        let old = try XCTUnwrap(Picture(window))
        XCTAssertGreaterThan(old.logo(from: before - 180), 800, "the large logo isn't found")

        field.becomeFirstResponder()
        // For a second, and on a slow machine until there are enough pictures.
        var moved = 0
        let start = Date()
        while Date().timeIntervalSince(start) < 1 || moved <= 5 && Date().timeIntervalSince(start) < 15 {
            try await Task.sleep(for: .milliseconds(15))
            guard top() < before - 50 else { continue }
            let now = try XCTUnwrap(Picture(window))
            // UIKit has moved the form, but the screen still shows the last frame: the form is where it was.
            guard now.changed(from: old, below: before - 10) > 500 else { continue }
            moved += 1
            // From the group's top edge down, where the large logo was.
            XCTAssertLessThan(now.logo(from: top() - 10), 150, "the logo is over the form, picture \(moved)")
        }
        XCTAssertGreaterThan(moved, 5, "the form didn't move")
    }

    private static func fields(_ v: UIView) -> [UITextField] { ((v as? UITextField).map { [$0] } ?? []) + v.subviews.flatMap(fields) }

    /// The window as it is on screen now, one pixel per point.
    @MainActor
    private struct Picture {
        let width: Int, height: Int
        private var pixels: [UInt8]

        init?(_ window: UIWindow) {
            width = Int(window.bounds.width); height = Int(window.bounds.height)
            pixels = [UInt8](repeating: 0, count: width * height * 4)
            let (w, h) = (width, height)
            let drawn = pixels.withUnsafeMutableBytes { p in
                guard let c = CGContext(data: p.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                                        space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return false }
                c.translateBy(x: 0, y: CGFloat(h))
                c.scaleBy(x: 1, y: -1)
                UIGraphicsPushContext(c)
                defer { UIGraphicsPopContext() }
                return window.drawHierarchy(in: window.bounds, afterScreenUpdates: false)
            }
            if !drawn { return nil }
        }

        /// The pixels in the 180 pt from `y` down.
        private func band(_ y: CGFloat) -> StrideTo<Int> { stride(from: Int(y) * width * 4, to: min(Int(y) + 180, height) * width * 4, by: 4) }

        /// How many pixels in the 180 pt from `y` down have the logo's coral, also half faded. The cursor has about 50.
        func logo(from y: CGFloat) -> Int {
            band(y).count { i in
                abs(i / 4 % width - width / 2) < 70 && Int(pixels[i]) > 110 && Int(pixels[i]) - Int(pixels[i + 2]) > 50
            }
        }

        /// How many pixels in the 180 pt from `y` down differ from `other`.
        func changed(from other: Picture, below y: CGFloat) -> Int {
            band(y).count { i in abs(Int(pixels[i]) - Int(other.pixels[i])) > 12 }
        }
    }
}
