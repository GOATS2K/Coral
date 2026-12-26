#if DEBUG
import SwiftUI

/// Task 377's states with fake colours: a page on Home lights the Home tab and the chrome; the hidden Artists tab
/// keeps the playing cover's colours. Each column is the real hub of that tab, with that tab's own accent.
enum LightingDesign {
    static let playing = URL(string: "design://playing")!
    static let page = URL(string: "design://page")!

    /// A Lighting whose covers have fixed colours: the playing one red, the page one blue.
    @MainActor static func lighting() -> Lighting {
        let l = Lighting()
        l.extract = { url in CoverColors(hue: url == page ? 210 : 8, saturation: 0.7, meanLuminance: 0.4) }
        return l
    }

    struct Board: View {
        @State private var lighting = LightingDesign.lighting()

        var body: some View {
            HStack(alignment: .top, spacing: 12) {
                column(.home, "On screen")
                column(.library, "Hidden")
            }
            .padding(12)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .background(Theme.ground)
            .environment(lighting)
            .environment(lighting.chrome)
            .task {
                // Both tabs lit by what's playing, then a page on Home lights Home and the chrome.
                lighting.update(tab: .library, atRoot: true, nowPlayingOpen: false, playing: LightingDesign.playing)
                // Let the fake colour extraction finish before the next change.
                try? await Task.sleep(for: .milliseconds(100))
                lighting.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: LightingDesign.playing)
                lighting.update(tab: .home, atRoot: false, nowPlayingOpen: false, playing: LightingDesign.playing)
                lighting.lightPage(LightingDesign.page, in: .home)
            }
        }

        private func column(_ s: Section, _ label: String) -> some View {
            VStack(alignment: .leading, spacing: 8) {
                Text("\(s.title) · \(label)").font(.footnote.weight(.semibold)).foregroundStyle(Theme.dim)
                HubView(section: s)
                    .modifier(TabAccent(accent: lighting.tabs[s]!))
                    .environment(\.tabSection, s)
                    .frame(height: 300)
                    .clipShape(RoundedRectangle(cornerRadius: 12))
                    .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(Theme.dim.opacity(0.3)))
            }
        }
    }
}

#Preview("Lighting: page on Home, Artists hidden") { LightingDesign.Board().environment(AppModel()) }
#Preview("Lighting, light") { LightingDesign.Board().environment(AppModel()).preferredColorScheme(.light) }
#endif
