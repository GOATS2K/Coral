import SwiftUI

/// A sheet's centred title between Cancel and Done/Create: it keeps clear of them as the text grows (Larger Text).
struct SheetTitle: View {
    let text: String
    @ScaledMetric(relativeTo: .body) private var side: CGFloat = 72
    var body: some View {
        Text(text).font(.headline).lineLimit(1).minimumScaleFactor(0.7)
            .padding(.horizontal, side).accessibilityAddTraits(.isHeader)
    }
}

/// New playlist's placeholder and disabled colours, dark and light.
enum NewPlaylistInk {
    private static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let placeholder = dyn(UIColor(hex: 0x4F5A67), UIColor(hex: 0x9AA3AE))
    static let disabled = dyn(UIColor(hex: 0x111821, alpha: 0.28), UIColor(hex: 0xEEF2F6, alpha: 0.3))
}

/// The text field on New playlist and Add folder.
enum SheetField {
    private static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let fill = dyn(UIColor(hex: 0x111821, alpha: 0.056), UIColor(white: 1, alpha: 0.08))
    static let edge = dyn(UIColor(hex: 0x111821, alpha: 0.098), UIColor(white: 1, alpha: 0.14))
    static let caret = dyn(UIColor(hex: 0x7C403C), UIColor(hex: 0xFF6B5E))
}

/// 0.5pt hairlines across the content width.
enum PlaylistsLine {
    static let color = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.112) : UIColor(white: 1, alpha: 0.16) })
}
