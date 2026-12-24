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
        XCTAssertGreaterThan(logo(in: window, from: before - 180), 800, "the large logo isn't found")

        field.becomeFirstResponder()
        var moved = 0
        let end = Date().addingTimeInterval(1)
        while Date() < end {
            try await Task.sleep(for: .milliseconds(15))
            guard top() < before - 50 else { continue }
            moved += 1
            // From the group's top edge down, where the large logo was.
            XCTAssertLessThan(logo(in: window, from: top() - 10), 150, "the logo is over the form, picture \(moved)")
        }
        XCTAssertGreaterThan(moved, 5, "the form didn't move")
    }

    private static func fields(_ v: UIView) -> [UITextField] { ((v as? UITextField).map { [$0] } ?? []) + v.subviews.flatMap(fields) }

    /// How many points in the 180 pt from `y` down have the logo's coral, also half faded. The cursor has about 50.
    private func logo(in window: UIWindow, from y: CGFloat) -> Int {
        let w = Int(window.bounds.width), h = 180
        var pixels = [UInt8](repeating: 0, count: w * h * 4)
        pixels.withUnsafeMutableBytes { p in
            guard let c = CGContext(data: p.baseAddress, width: w, height: h, bitsPerComponent: 8, bytesPerRow: w * 4,
                                    space: CGColorSpaceCreateDeviceRGB(), bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue) else { return }
            c.translateBy(x: 0, y: CGFloat(h))
            c.scaleBy(x: 1, y: -1)
            UIGraphicsPushContext(c)
            _ = window.drawHierarchy(in: window.bounds.offsetBy(dx: 0, dy: -y), afterScreenUpdates: false)
            UIGraphicsPopContext()
        }
        return stride(from: 0, to: pixels.count, by: 4).count { i in
            let x = i / 4 % w
            return abs(x - w / 2) < 70 && Int(pixels[i]) > 110 && Int(pixels[i]) - Int(pixels[i + 2]) > 50
        }
    }
}
