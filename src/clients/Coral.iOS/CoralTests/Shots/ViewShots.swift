import SwiftUI
import UIKit
import XCTest
@testable import Coral

/// Shoots the views in `ShotCases` in light and dark and saves them as PNGs. Skipped unless CORAL_SHOTS is set.
/// - CORAL_SHOTS: the folder for the PNGs (`<name>-light.png`, `<name>-dark.png`).
/// - CORAL_SHOT: the case names to shoot, separated by commas. All cases without it.
/// - CORAL_SHOT_SIZE: the window, "375x667" for an iPhone SE. The simulator's screen without it. The status bar's
///   height is added, because the window keeps the simulator's.
/// Each view gets its own UIWindow on the app's scene, with the app's environment and fake data.
@MainActor
final class ViewShots: XCTestCase {
    func testShoot() async throws {
        let env = ProcessInfo.processInfo.environment
        guard let folder = env["CORAL_SHOTS"], !folder.isEmpty else { throw XCTSkip("Set CORAL_SHOTS to a folder to shoot views.") }
        let names = (env["CORAL_SHOT"] ?? "").split(separator: ",").map { $0.trimmingCharacters(in: .whitespaces) }.filter { !$0.isEmpty }
        let unknown = names.filter { n in !ShotCases.all.contains { $0.name == n } }
        guard unknown.isEmpty else {
            return XCTFail("No shot case \(unknown.joined(separator: ", ")). Cases: \(ShotCases.all.map(\.name).joined(separator: ", "))")
        }
        let cases = names.isEmpty ? ShotCases.all : ShotCases.all.filter { names.contains($0.name) }
        let out = URL(fileURLWithPath: folder, isDirectory: true)
        try FileManager.default.createDirectory(at: out, withIntermediateDirectories: true)

        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first, "The app has no window scene.")
        for c in cases {
            for (style, suffix) in [(UIUserInterfaceStyle.light, "light"), (.dark, "dark")] {
                let png = try await shoot(c, style: style, scene: scene)
                let file = out.appendingPathComponent("\(c.name)-\(suffix).png")
                try png.write(to: file)
                print("ViewShots: wrote \(file.path)")
            }
        }
    }

    private func shoot(_ c: ShotCases.Case, style: UIUserInterfaceStyle, scene: UIWindowScene) async throws -> Data {
        let root = c.view().environment(AppModel(store: nil)).environment(Accent()).foregroundStyle(Theme.fg)
        let window = UIWindow(windowScene: scene)
        window.overrideUserInterfaceStyle = style
        window.windowLevel = .alert + 1
        if c.largest { window.traitOverrides.preferredContentSizeCategory = .accessibilityExtraExtraExtraLarge }
        if let size = ProcessInfo.processInfo.environment["CORAL_SHOT_SIZE"]?.split(separator: "x").compactMap({ Double($0) }), size.count == 2 {
            window.frame = CGRect(x: 0, y: 0, width: size[0], height: size[1] + scene.keyWindow!.safeAreaInsets.top - 20)
        }
        window.rootViewController = UIHostingController(rootView: root)
        window.makeKeyAndVisible()
        defer {
            window.rootViewController?.dismiss(animated: false)
            window.isHidden = true
            window.rootViewController = nil
        }
        // Long enough for a sheet to finish sliding in and for layout to settle.
        try await Task.sleep(for: .seconds(1.5))
        let format = UIGraphicsImageRendererFormat()
        format.scale = window.screen.scale
        let image = UIGraphicsImageRenderer(bounds: window.bounds, format: format).image { _ in
            _ = window.drawHierarchy(in: window.bounds, afterScreenUpdates: true)
        }
        return try XCTUnwrap(image.pngData())
    }
}
