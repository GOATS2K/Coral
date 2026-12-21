import SwiftUI

/// The Wash for a few cover colours, Now playing's (top) and the library pages' (bottom), for the shots and
/// previews of task 386. A fixed dot grid phase, so two runs give the same pixels.
enum WashDesign {
    static let colors = [
        CoverColors(hue: 5, saturation: 0.9, meanLuminance: 0.4),
        CoverColors(hue: 48, saturation: 0.7, meanLuminance: 0.6),
        CoverColors(hue: 130, saturation: 0.35, meanLuminance: 0.3),
        CoverColors(hue: 222, saturation: 0.6, meanLuminance: 0.2),
        CoverColors(hue: 290, saturation: 0.12, meanLuminance: 0.5),
    ]

    struct Board: View {
        var body: some View {
            VStack(spacing: 0) {
                row(page: false)
                row(page: true)
            }
            .frame(width: 390, height: 844)
            .environment(\.dotGridPhase, 0)
        }

        private func row(page: Bool) -> some View {
            HStack(spacing: 0) {
                ForEach(WashDesign.colors.indices, id: \.self) { i in
                    Swatch(colors: WashDesign.colors[i], page: page)
                }
            }
        }
    }

    /// One Wash, with the accent colours that sit on it.
    private struct Swatch: View {
        let colors: CoverColors
        let page: Bool
        @State private var accent: Accent

        init(colors: CoverColors, page: Bool) {
            self.colors = colors
            self.page = page
            let a = Accent()
            a.set(colors: colors)
            _accent = State(initialValue: a)
        }

        var body: some View {
            ZStack(alignment: .bottom) {
                Wash(glow: nil, height: 422, page: page)
                VStack(alignment: .leading, spacing: 4) {
                    Text("Aa").font(.headline).foregroundStyle(page ? accent.pageCoral : accent.coral)
                    Text("Aa").font(.subheadline).foregroundStyle(accent.litText)
                    Text("Aa").font(.subheadline).foregroundStyle(accent.playingText)
                    Text("Aa").font(.footnote).foregroundStyle(accent.secondary)
                    accent.progress.frame(height: 2)
                    accent.playingBars.frame(height: 2)
                }
                .padding(8)
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(.bottom, 40)
            }
            .environment(accent)
        }
    }
}

#Preview("Wash, dark") { WashDesign.Board().preferredColorScheme(.dark) }
#Preview("Wash, light") { WashDesign.Board().preferredColorScheme(.light) }
