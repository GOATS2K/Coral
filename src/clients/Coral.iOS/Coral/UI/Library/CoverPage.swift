import SwiftUI

/// The page of an album or a mix: the square cover under a 44pt bar, and a glass panel that slides up over it.
struct CoverPage<Panel: View, Items: View>: View {
    @Environment(Accent.self) private var accent
    /// Offline, the original when the download kept it, else the medium cover cards have cached.
    let cover: URL?
    let coverLabel: String
    let back: String
    let title: String?
    @ViewBuilder let panel: () -> Panel
    @ViewBuilder let menu: () -> Items
    /// The offset is observed only by the views that follow it; `scrolled` changes once per crossing.
    @State private var pageScroll = SheetScroll()
    @State private var scrolled = false

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            let top = geo.safeAreaInsets.top
            ZStack(alignment: .top) {
                // The glow sits under the art (374) and rides up with the panel (-120).
                OffsetReader(scroll: pageScroll) { y in Wash(glow: accent.glow, height: geo.size.height + top + geo.safeAreaInsets.bottom, glowY: max(-120, 374 - y), page: true) }
                    .ignoresSafeArea()
                // The art sits under the top bar, so the bar never covers it.
                Cover(url: cover, radius: 0)
                    .frame(width: w, height: w)
                    .clipped()
                    // The glass slides over the art; the art darkens as it is covered.
                    .overlay(OffsetReader(scroll: pageScroll) { y in ArtCover(progress: max(0, y / w)) })
                    .padding(.top, PageBar<AnyView>.height)
                    .accessibilityLabel(coverLabel)
                ScrollView(showsIndicators: false) {
                    VStack(spacing: 0) {
                        Color.clear.frame(height: PageBar<AnyView>.height + w)
                        panel()
                            .frame(maxWidth: .infinity, minHeight: geo.size.height - PageBar<AnyView>.height, alignment: .top)
                            .background(alignment: .top) { PanelGlass().padding(.bottom, -1200) }
                    }
                    .pinnedAtTop()
                }
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, v in
                    pageScroll.y = max(0, v)
                    // Frosted once the panel reaches the bar.
                    let s = v > w - 8
                    if s != scrolled { scrolled = s }
                }
                PageBar(back: back, title: scrolled ? title : nil, frosted: scrolled, menu: menu)
                    .overlay { if !scrolled { OfflinePill() } }
            }
            .animation(.easeOut(duration: 0.18), value: scrolled)
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
    }
}
